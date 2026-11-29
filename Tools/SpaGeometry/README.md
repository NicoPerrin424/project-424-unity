# Spa source geometry

The model supplied in the Team's [Track models archive](https://drive.google.com/file/d/1Asork_4i1lSpWwkMvMZHIg-ZvzqJw058/view) is retained losslessly in gzip parts below GitHub's individual file limit. `manifest.json` records the original archive hash, model hashes, sizes and importer metadata/GUIDs. The raw FBX files are ignored by Git.

Unity restores missing FBX files automatically after editor scripts compile. Use **PERRINN 424 → Circuits → Spa → Restore and verify geometry**, or `-executeMethod Perrinn424.EditorTools.SpaGeometry.Restore`, to verify explicitly. Locally modified FBX files are preserved and reported rather than overwritten. Restoration is bounded to two known files, 16 parts each and 1 GiB per file; output is size/SHA-256 checked before replacement.

Run `python3 Tools/SpaGeometry/pack.py` only when intentionally replacing the source models and their matching importer metadata. Retain the supplied source provenance and confirm distribution rights before a public asset release.
