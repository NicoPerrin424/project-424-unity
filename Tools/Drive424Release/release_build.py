"""Display identity for one complete signed release; never an access or lap-eligibility signal."""
import hashlib
import re

TRACKS = ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps')


def release_fingerprint(config):
    fields = ['Drive424Release/v1', config['platform'], config['track'], config['id'],
              str(config['version']), config.get('competition', {}).get('id', '')]
    for path, file in sorted(config['files'].items()):
        fields.extend((path, str(file['size']), file['sha256'], file.get('object', '')))
    return hashlib.sha256(('\n'.join(fields) + '\n').encode()).hexdigest()


def valid_build(build):
    return (isinstance(build, dict) and set(build) == {'number', 'launcherId', 'circuits'}
            and type(build['number']) is int and 1 <= build['number'] <= 999999
            and isinstance(build['launcherId'], str) and re.fullmatch('[a-f0-9]{64}', build['launcherId'])
            and isinstance(build['circuits'], dict) and 'nordschleife' in build['circuits']
            and set(build['circuits']) <= set(TRACKS)
            and all(isinstance(value, str) and re.fullmatch('[a-f0-9]{64}', value)
                    for value in build['circuits'].values()))


def build_number(stores, launcher_id, track):
    """A legacy, preview or mixed installation must not claim a coherent release number."""
    if track not in TRACKS or track not in stores:
        return 0
    regular = {name: store.config for name, store in stores.items() if name in TRACKS}
    build = regular[track].get('build')
    if not valid_build(build) or build['launcherId'] != launcher_id:
        return 0
    if set(build['circuits']) != set(regular):
        return 0
    if any(config.get('build') != build or release_fingerprint(config) != build['circuits'][name]
           for name, config in regular.items()):
        return 0
    return build['number']
