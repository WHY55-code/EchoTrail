"""Build local release files after build.ps1 and sign-update.ps1."""
import hashlib, json, re, shutil, zipfile
from pathlib import Path
root = Path(__file__).resolve().parent
version = re.search(r'AssemblyVersion\("(\d+\.\d+\.\d+)\.0"', (root/'src/AssemblyInfo.cs').read_text('utf-8')).group(1)
tag = 'v'+version
folder = root/'发布'/tag
prefix = 'EchoTrail-'+version
def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream,'sha256').hexdigest()
def package():
    shutil.copyfile(root/'RELEASE_NOTES.md',folder/'RELEASE_NOTES.md')
    files = [folder/(prefix+'-update.zip'+suffix) for suffix in ('','.sig')]
    with zipfile.ZipFile(files[0]) as z:
        assert z.read('EchoTrail.exe') == (root/'dist/EchoTrail.exe').read_bytes()
    metadata = dict(tag_name=tag,body=(folder/'RELEASE_NOTES.md').read_text('utf-8'),
                    draft=False,prerelease=False,assets=[
        dict(name=f.name, browser_download_url=f'https://github.com/WHY55-code/EchoTrail/releases/download/{tag}/{f.name}',
             size=f.stat().st_size,sha256=digest(f)) for f in files])
    manifest = folder/'latest.json'
    manifest.write_text(json.dumps(metadata,ensure_ascii=False,separators=(',',':')),encoding='utf-8')
    files.append(manifest)
    source = folder/(prefix+'-source.zip')
    with zipfile.ZipFile(source,'w',zipfile.ZIP_DEFLATED) as z:
        for f in ['README.txt','RELEASE_NOTES.md','app.ico','app.manifest','build.ps1','make-icon.ps1','sign-update.ps1','package-local.py','tests/run.ps1','tests/UpdateTests.cs']:
            z.write(root/f,f)
        for f in (root/'src').iterdir():
            if f.suffix in ('.cs','.py','.onnx','.txt'):
                z.write(f,f.relative_to(root))
    files.append(source)
    full = folder/(prefix+'-win-x64.zip')
    with zipfile.ZipFile(full,'w',zipfile.ZIP_DEFLATED,compresslevel=5) as z:
        z.write(root/'dist/EchoTrail.exe','EchoTrail/EchoTrail.exe')
        z.write(root/'README.txt','EchoTrail/README.txt')
        for f in (root/'dist/local-speech').rglob('*'):
            if f.is_file() and '__pycache__' not in f.parts and f.suffix!='.pyc':
                z.write(f,'EchoTrail/'+f.relative_to(root/'dist').as_posix())
    files.append(full)
    for f in (source,full):
        with zipfile.ZipFile(f) as z:
            assert z.testzip() is None
            print(f.name,len(z.namelist()))
    (folder/'SHA256SUMS.txt').write_text(''.join(digest(f)+'  '+f.name+'\n' for f in files),encoding='utf-8')
if __name__=='__main__':
    package()
