/** Free release signing. Only the public key and detached signature leave macOS Keychain. */
import {createHash, createPublicKey, verify as verifySignature} from 'node:crypto';
import {readFile, writeFile, mkdir, stat} from 'node:fs/promises';
import {createReadStream} from 'node:fs';
import {homedir} from 'node:os';
import {resolve, dirname} from 'node:path';
import {fileURLToPath} from 'node:url';
import {spawnSync} from 'node:child_process';

const tool=dirname(fileURLToPath(import.meta.url));
export function updateMessage(size, sha256, launcherId, sequence, platform='windows') {
 if(!Number.isSafeInteger(size)||size<=0||size>256*1024**2||!/^[a-f0-9]{64}$/.test(sha256)
  ||!/^[a-f0-9]{64}$/.test(launcherId)||!Number.isSafeInteger(sequence)||sequence<=0)throw Error('Invalid signed update metadata');
 if(!['windows','macos'].includes(platform))throw Error('Invalid update platform');
 return Buffer.from(`Drive424Update/v1\n${platform}\n${size}\n${sha256}\n${launcherId}\n${sequence}\n`);
}
export function verifyUpdate(key, metadata, platform=metadata.platform||'windows') {
 if(!key||Object.keys(key).sort().join(',')!=='exponent,modulus'||key.exponent!=='AQAB'
  ||typeof key.modulus!=='string'||!/^[A-Za-z0-9+/]{512}$/.test(key.modulus)||Buffer.from(key.modulus,'base64')[0]<128
  ||typeof metadata.update?.signature!=='string'||!/^[A-Za-z0-9+/]{512}$/.test(metadata.update.signature))throw Error('Invalid update key or signature');
 const publicKey=createPublicKey({key:{kty:'RSA',n:Buffer.from(key.modulus,'base64').toString('base64url'),e:'AQAB'},format:'jwk'});
 if(!verifySignature('RSA-SHA256',updateMessage(metadata.size,metadata.sha256,metadata.launcherId,metadata.update.sequence,platform),publicKey,Buffer.from(metadata.update.signature,'base64')))
  throw Error('Update signature verification failed');
}
export async function keychain(command,input) {
 if(process.platform!=='darwin')throw Error('Sign releases on the Mac holding the Keychain release key');
 const source=await readFile(resolve(tool,'update-signing.swift'));
 const cache=resolve(homedir(),'.cache/perrinn-drive424');await mkdir(cache,{recursive:true,mode:0o700});
 const helper=resolve(cache,'update-key-'+createHash('sha256').update(source).digest('hex').slice(0,16));
 try {await stat(helper);}catch(error){
  if(error.code!=='ENOENT')throw error;
  const compile=spawnSync('/usr/bin/swiftc',[resolve(tool,'update-signing.swift'),'-o',helper],{encoding:'utf8',timeout:120000,maxBuffer:16384});
  if(compile.status!==0)throw Error('Could not build the Keychain signing helper: '+(compile.stderr||'compiler unavailable'));
 }
 const result=spawnSync(helper,[command],{input,encoding:'utf8',timeout:60000,maxBuffer:16384});
 if(result.status!==0)throw Error(result.stderr?.trim()||'Keychain signing unavailable or declined');
 return result.stdout.trim();
}
async function readSmall(path) {
 if((await stat(path)).size>16384)throw Error('Oversized release metadata');
 return JSON.parse(await readFile(path,'utf8'));
}
export async function main(args=process.argv.slice(2)) {
 const publicPath=resolve(tool,'update-public-key.json');
 if(args.length===1&&args[0]==='--init') {
  let existing;try{existing=await readSmall(publicPath);}catch(error){if(error.code!=='ENOENT')throw error;}
  const der=Buffer.from(await keychain(existing?'public':'init'),'base64');
  const jwk=createPublicKey({key:der,format:'der',type:'pkcs1'}).export({format:'jwk'});
  const key={modulus:Buffer.from(jwk.n,'base64url').toString('base64'),exponent:jwk.e};
  if(existing&&(existing.modulus!==key.modulus||existing.exponent!==key.exponent||Object.keys(existing).length!==2))throw Error('The pinned public key differs from Keychain; do not replace it silently');
  if(!existing)await writeFile(publicPath,JSON.stringify(key,null,2)+'\n',{flag:'wx'});
  console.log('Release key ready in macOS Keychain; only update-public-key.json is exported.');return;
 }
 if(args.length!==2||args[0]!=='--setup')throw Error('Use --init or --setup <candidate/Drive424Setup.exe or Drive424Setup.dmg>');
 const setup=resolve(args[1]),folder=dirname(setup);
 const metadata=await readSmall(resolve(folder,'launcher.json'));
 const platform=metadata.platform;
 if(!['windows','macos'].includes(platform)||!setup.endsWith(platform==='windows'?'/Drive424Setup.exe':'/Drive424Setup.dmg'))throw Error('Select the matching platform installer');
 const embedded=await readSmall(resolve(folder,platform==='windows'?'InstallerSource/Connection/updater.json':'image-root/Install Drive 424.app/Contents/Resources/Payload/Drive 424.app/Contents/Resources/Connection/updater.json'));
 const key=await readSmall(publicPath);
 if(JSON.stringify(embedded.key)!==JSON.stringify(key))throw Error('Candidate must embed the pinned release public key');
 const hash=createHash('sha256');let size=0;
 for await(const chunk of createReadStream(setup,{highWaterMark:1024**2})){
  size+=chunk.length;if(size>256*1024**2)throw Error('Setup exceeds 256 MiB');hash.update(chunk);
 }
 const sha256=hash.digest('hex'),sequence=embedded.sequence;
 const signature=await keychain('sign',updateMessage(size,sha256,metadata.launcherId,sequence,platform));
 const signed={...metadata,size,sha256,update:{sequence,signature}};
 verifyUpdate(key,signed);
 await writeFile(resolve(folder,'launcher.json'),JSON.stringify(signed,null,2)+'\n');
 console.log('Installer signed and verified with the pinned PERRINN release key.');
}
if(process.argv[1]&&resolve(process.argv[1])===fileURLToPath(import.meta.url))await main();
