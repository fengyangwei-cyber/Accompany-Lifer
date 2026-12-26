"""为全部 dialogue 节点生成可替换的中文角色语音。

依赖（仅生成时需要，游戏运行不依赖）：
  pip install edge-tts

输出：
  public/audio/voice/scene_xxxx.<node>.mp3
  content/data/voiceover_manifest.json

这些文件是“试玩配音包”：不同角色使用不同中文声线、语速与音高；
后续拿到真人录音时，只需按 manifest 中的文件名替换 MP3，无需修改剧情。
"""

from __future__ import annotations

import asyncio
import hashlib
import json
import re
from pathlib import Path

import edge_tts


ROOT = Path(__file__).resolve().parents[1]
SCENE_DIR = ROOT / "content" / "scenes"
VOICE_DIR = ROOT / "public" / "audio" / "voice"
MANIFEST_PATH = ROOT / "content" / "data" / "voiceover_manifest.json"

# 每个角色保留独立的说话质感；正式真人配音可按同一角色名整组替换。
VOICE_PROFILES = {
    "主理人": {"voice": "zh-CN-YunjianNeural", "rate": "-4%", "pitch": "-3Hz"},
    "阿倾": {"voice": "zh-CN-YunxiNeural", "rate": "-2%", "pitch": "+3Hz"},
    "林国平": {"voice": "zh-CN-YunjianNeural", "rate": "-13%", "pitch": "-12Hz"},
    "林小满": {"voice": "zh-CN-XiaoxiaoNeural", "rate": "+0%", "pitch": "+1Hz"},
    "站务员": {"voice": "zh-CN-YunyangNeural", "rate": "+2%", "pitch": "-2Hz"},
    "老挂钟": {"voice": "zh-CN-YunjianNeural", "rate": "-16%", "pitch": "-18Hz"},
    "旧茶盏": {"voice": "zh-CN-XiaoyiNeural", "rate": "-4%", "pitch": "+12Hz"},
    "鲸鲸": {"voice": "zh-CN-XiaoyiNeural", "rate": "-3%", "pitch": "+5Hz"},
    "门边台灯": {"voice": "zh-CN-XiaoxiaoNeural", "rate": "-5%", "pitch": "+8Hz"},
}


def slug(value: str) -> str:
    cleaned = re.sub(r"[^a-zA-Z0-9_-]+", "_", value).strip("_")
    if not cleaned:
        raise ValueError(f"无法生成语音文件名：{value}")
    return cleaned


def collect_dialogues() -> list[dict]:
    dialogues: list[dict] = []
    for scene_path in sorted(SCENE_DIR.glob("*.json")):
        scene = json.loads(scene_path.read_text(encoding="utf-8"))
        for node in scene.get("nodes", []):
            if node.get("type") != "dialogue":
                continue
            speaker = node["speaker"]
            if speaker not in VOICE_PROFILES:
                raise KeyError(f"角色缺少语音声线配置：{speaker} @ {node['id']}")
            dialogues.append(
                {
                    "id": node["id"],
                    "scene": scene["id"],
                    "speaker": speaker,
                    "text": node["text"],
                }
            )
    return dialogues


async def generate_one(
    item: dict,
    semaphore: asyncio.Semaphore,
    previous: dict,
    results: dict,
) -> None:
    profile = VOICE_PROFILES[item["speaker"]]
    text_hash = hashlib.sha1(item["text"].encode("utf-8")).hexdigest()[:16]
    profile_key = "|".join([profile["voice"], profile["rate"], profile["pitch"]])
    filename = f"{slug(item['id'])}.mp3"
    target = VOICE_DIR / filename
    old_entry = previous.get(item["id"])
    manifest_reusable = (
        old_entry
        and old_entry.get("file") == filename
        and old_entry.get("text_hash") == text_hash
        and old_entry.get("profile_key") == profile_key
        and target.exists()
        and target.stat().st_size > 1_000
    )
    # 首次批量生成若中途网络超时，manifest 可能尚未落盘；已有完整 MP3 可直接复用。
    recovered_existing = (
        old_entry is None and target.exists() and target.stat().st_size > 1_000
    )
    reusable = bool(manifest_reusable or recovered_existing)
    if not reusable:
        last_error: Exception | None = None
        async with semaphore:
            for attempt in range(5):
                try:
                    communicator = edge_tts.Communicate(
                        item["text"],
                        voice=profile["voice"],
                        rate=profile["rate"],
                        pitch=profile["pitch"],
                    )
                    await communicator.save(str(target))
                    if target.stat().st_size < 1_000:
                        raise RuntimeError("生成的音频异常地小")
                    last_error = None
                    break
                except Exception as error:  # noqa: BLE001 - 网络生成需要保留最终原因
                    last_error = error
                    await asyncio.sleep(1.5 * (attempt + 1))
        if last_error is not None:
            raise RuntimeError(f"生成失败：{item['id']} / {item['speaker']}") from last_error
        print(f"[voice] {item['id']} -> {filename}")
    else:
        print(f"[reuse] {item['id']}")

    results[item["id"]] = {
        "file": filename,
        "speaker": item["speaker"],
        "text_hash": text_hash,
        "profile_key": profile_key,
    }


async def main() -> None:
    VOICE_DIR.mkdir(parents=True, exist_ok=True)
    previous = {}
    if MANIFEST_PATH.exists():
        previous = json.loads(MANIFEST_PATH.read_text(encoding="utf-8")).get("voices", {})
    dialogues = collect_dialogues()
    results: dict[str, dict] = {}
    semaphore = asyncio.Semaphore(3)
    await asyncio.gather(
        *(generate_one(item, semaphore, previous, results) for item in dialogues)
    )
    manifest = {
        "version": "v1",
        "generator": "edge-tts",
        "profiles": VOICE_PROFILES,
        "voices": dict(sorted(results.items())),
    }
    MANIFEST_PATH.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    total_bytes = sum((VOICE_DIR / entry["file"]).stat().st_size for entry in results.values())
    print(f"[done] {len(results)} dialogue clips, {total_bytes / 1024 / 1024:.2f} MB")


if __name__ == "__main__":
    asyncio.run(main())
