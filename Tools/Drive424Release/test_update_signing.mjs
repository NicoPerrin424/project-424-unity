import assert from 'node:assert/strict';
import {test} from 'node:test';
import {generateKeyPairSync,createHash,sign} from 'node:crypto';
import {spawnSync} from 'node:child_process';
import {dirname} from 'node:path';
import {fileURLToPath} from 'node:url';
import {updateMessage,verifyUpdate} from './sign_windows.mjs';
const tool=dirname(fileURLToPath(import.meta.url));
function fixture(platform='windows') {
 const {privateKey,publicKey}=generateKeyPairSync('rsa',{modulusLength:3072});
 const jwk=publicKey.export({format:'jwk'}),key={modulus:Buffer.from(jwk.n,'base64url').toString('base64'),exponent:jwk.e};
 const metadata={platform,size:128,sha256:createHash('sha256').update('fixture').digest('hex'),launcherId:'a'.repeat(64),update:{sequence:5}};
 metadata.update.signature=sign('RSA-SHA256',updateMessage(metadata.size,metadata.sha256,metadata.launcherId,metadata.update.sequence,platform),privateKey).toString('base64');
 return {key,metadata};
}
test('release signatures bind size, exact bytes, launcher identity and sequence to the pinned key',()=>{
 const {key,metadata}=fixture();verifyUpdate(key,metadata);
 for(const change of [{size:129},{sha256:'b'.repeat(64)},{launcherId:'c'.repeat(64)},{update:{...metadata.update,sequence:6}},
  {update:{...metadata.update,signature:'A'.repeat(512)}}])assert.throws(()=>verifyUpdate(key,{...metadata,...change}),/verification failed/);
 assert.throws(()=>verifyUpdate(fixture().key,metadata),/verification failed/);
});
test('malformed keys, signature encodings and unbounded metadata are rejected',()=>{
 const {key,metadata}=fixture();
 for(const change of [{size:0},{size:256*1024**2+1},{update:{...metadata.update,sequence:1.5}},
  {update:{...metadata.update,signature:'!'.repeat(512)}}])assert.throws(()=>verifyUpdate(key,{...metadata,...change}));
 for(const invalid of [{...key,private:'no'},{...key,exponent:'Aw=='},{...key,modulus:'x'}])assert.throws(()=>verifyUpdate(invalid,metadata));
});
for(const platform of ['windows','macos'])test(platform+' verifier and Node signer share a canonical platform-specific message',()=>{
 const {key,metadata}=fixture(platform);
 const python=spawnSync('python3',['-B','-c',"from update_signature import message; import sys; sys.stdout.buffer.write(message(int(sys.argv[1]),sys.argv[2],sys.argv[3],int(sys.argv[4]),sys.argv[5]))",String(metadata.size),metadata.sha256,metadata.launcherId,String(metadata.update.sequence),platform],{cwd:tool,timeout:5000});
 assert.equal(python.status,0,python.stderr?.toString());
 assert.deepEqual(python.stdout,updateMessage(metadata.size,metadata.sha256,metadata.launcherId,metadata.update.sequence,platform));
 verifyUpdate(key,metadata,platform);
 assert.throws(()=>verifyUpdate(key,metadata,platform==='windows'?'macos':'windows'),/verification failed/);
});
test('Mac native OpenSSL verification accepts the release signature and rejects altered bytes',{skip:process.platform!=='darwin'},()=>{
 const {key,metadata}=fixture('macos');
 const script="import json,sys,subprocess; from update_signature import message,verify; item=json.load(sys.stdin); m=item['metadata']; payload=message(m['size'],m['sha256'],m['launcherId'],m['update']['sequence'],'macos'); verify(item['key'],payload,m['update']['signature']);\ntry: verify(item['key'],payload+b'changed',m['update']['signature'])\nexcept subprocess.CalledProcessError: pass\nelse: raise AssertionError('Altered payload accepted')";
 const result=spawnSync('python3',['-B','-c',script],{cwd:tool,input:JSON.stringify({key,metadata}),encoding:'utf8',timeout:15000});
 assert.equal(result.status,0,result.stderr);
});
