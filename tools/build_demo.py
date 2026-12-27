"""Build the offline Windows x64 demo from a clean staging directory."""
import hashlib
import os
import shutil
import subprocess
import tempfile
from datetime import datetime
from pathlib import Path

os.chdir(Path(__file__).resolve().parents[1])
sdk = Path(os.environ['LOCALAPPDATA']) / 'YoulingTools/dotnet10'
if not (sdk / 'dotnet.exe').exists():
    sdk = Path(shutil.which('dotnet.exe') or 'dotnet.exe').resolve().parent
dotnet = sdk / 'dotnet.exe'
npm = shutil.which('npm.cmd')
if not npm or not dotnet.exists():
    raise SystemExit('需要 Node.js 和 .NET 10 SDK')
out = Path('output') / datetime.now().strftime('Demo-%Y%m%d-%H%M%S')
out.mkdir(parents=True)
d = out / '01 可运行 Demo'
for task in (['ci', '--no-audit', '--no-fund'], ['run', 'build']):
    subprocess.run([npm, '--prefix', 'game', *task], check=True)
stage = tempfile.TemporaryDirectory()
src = Path(stage.name)
for name in ['Desktop', 'Gateway', 'Guard', 'Sense', 'StoryHost']:
    project = 'tools/StoryHost' if name == 'StoryHost' else 'src/Youling.' + name
    subprocess.run([dotnet, 'publish', project, '-c', 'Release', '--no-self-contained',
                    '-p:BaseOutputPath=' + str(src / 'bin') + '/', '-o', src / name], check=True)
shutil.copytree('game/dist', src / 'StoryHost/wwwroot')
runtime = src / 'runtime'
for name in ['dotnet.exe', 'LICENSE.txt', 'ThirdPartyNotices.txt']:
    runtime.mkdir(exist_ok=True)
    shutil.copy2(sdk / name, runtime)
for name in ['host/fxr', 'shared/Microsoft.NETCore.App', 'shared/Microsoft.WindowsDesktop.App', 'shared/Microsoft.AspNetCore.App']:
    latest = max((p for p in (sdk / name).glob('10.0.*') if p.name.split('.')[-1].isdigit()),
                 key=lambda p: int(p.name.split('.')[-1]))
    shutil.copytree(latest, runtime / name / latest.name)
for folder in ['Desktop', 'Sense', 'Gateway', 'Guard', 'runtime', 'StoryHost']:
    for p in (src / folder).rglob('*'):
        if not p.is_file() or p.suffix in ['.pdb', '.xml']:
            continue
        parts = p.relative_to(src).parts
        if 'runtimes' in parts and parts[parts.index('runtimes') + 1] not in ['win', 'win-x64']:
            continue
        target = d / p.relative_to(src)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(p, target)

for title, mode in [('01 一起开店', 'both'), ('02 只开桌宠', 'pet'), ('03 只玩游戏', 'game'), ('04 配置云端 API Key', 'cloud')]:
    launcher = ('@echo off\nsetlocal\nset "DOTNET_ROOT=%~dp0runtime"\n'
                'set "DOTNET_ROOT_X64=%DOTNET_ROOT%"\n'
                '"%DOTNET_ROOT%\\dotnet.exe" "%~dp0StoryHost\\StoryHost.dll" '
                + mode + '\nif errorlevel 1 pause\n')
    (d / (title + '.cmd')).write_text(launcher, encoding='ascii')

model = Path(os.environ.get('YOULING_MODELS') or Path.cwd().parent / 'YoulingModels') / 'u2netp.onnx'
if model.is_file():
    if hashlib.sha256(model.read_bytes()).hexdigest() != '309c8469258dda742793dce0ebea8e6dd393174f89934733ecc8b14c76f4ddd8':
        raise ValueError('照片抠图模型校验失败')
    (d / 'Models').mkdir()
    shutil.copy2(model, d / 'Models' / model.name)
else:
    print('未找到可选照片抠图模型，需此功能请先运行 Install-YoulingModel.ps1。')

shutil.copy2('tools/体验指南.txt', out / '00 请先读我.txt')
clips = sorted((Path('src/Youling.Desktop/Assets/theater')).glob('*.mp3'))
if len(clips) != 10 or any((d / 'Desktop/Assets/theater' / clip.name).read_bytes() != clip.read_bytes() for clip in clips):
    raise ValueError('小剧场配音缺失或与源文件不一致')
stage.cleanup()
env = dict(os.environ, DOTNET_ROOT=str((d / 'runtime').resolve()), DOTNET_ROOT_X64=str((d / 'runtime').resolve()))
subprocess.run([d / 'runtime/dotnet.exe', d / 'StoryHost/StoryHost.dll', 'check'], env=env, check=True)
print(out.resolve())
