"""用本案既有角色声线渲染过场对白。依赖 edge-tts。"""
import asyncio
import json
from pathlib import Path
import edge_tts

root = Path(__file__).resolve().parents[1]
data = root / 'content/data'
out = root / 'public/audio/epilogue'
out.mkdir(exist_ok=True)
lines = json.loads((data / 'epilogue.json').read_text(encoding='utf8'))
voices = json.loads((data / 'voiceover_manifest.json').read_text(encoding='utf8'))['profiles']
voices['小时候的小满'] = dict(voice='zh-CN-XiaoyiNeural', pitch='+18Hz', rate='-6%')


async def record(key, line, limit):
    if not line['speaker']:
        return
    target = out / (key + '.mp3')
    if target.exists() and target.stat().st_size > 1000:
        return
    profile = dict(voices[line['speaker']])
    if line['speaker'] == '林小满':
        profile['rate'] = '-13%'
    async with limit:
        for attempt in range(3):
            try:
                await edge_tts.Communicate(line['text'], **profile).save(str(target) + '.tmp')
                Path(str(target) + '.tmp').replace(target)
                return
            except Exception:
                if attempt == 2:
                    raise
                await asyncio.sleep(2)


async def main():
    limit = asyncio.Semaphore(3)
    await asyncio.gather(*(record(k, v, limit) for k, v in lines.items()))


if __name__ == '__main__':
    asyncio.run(main())
