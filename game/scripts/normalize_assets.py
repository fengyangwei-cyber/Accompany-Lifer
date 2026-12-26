"""美术样张正式化处理：去水印、裁切到规范尺寸、输出到正式资源目录。

用法：python scripts/normalize_assets.py
输入：assets/samples/ 下已过评审的样张；透明立绘的抠图产物在 assets/samples/matted/
输出：assets/images/{bg,char,obj}/ 下的正式资源

规则（docs/02_design/02 视觉规范 + 04 资源流程）：
- 背景：顶部对齐裁为 16:9 后缩放至 1920x1080（同时裁掉右下角水印区）
- 立绘/物品：必须为真透明 RGBA。ImageGen 的 transparent 参数不可靠，
  透明图一律先经 AI matting 抠图（buddy-image-processing）输出到 matted/，
  本脚本只校验、不伪造透明。
"""

from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
SAMPLES = ROOT / "assets" / "samples"
MATTED = SAMPLES / "matted"
IMAGES = ROOT / "assets" / "images"

BG_SIZE = (1920, 1080)

# 样张 -> 正式背景清单（第一案全部场景背景）
BACKGROUNDS: list[tuple[str, str]] = [
    ("bg_office_night.png", "bg_office_night.png"),
    ("bg_office_night_mind.png", "bg_office_night_mind.png"),
    ("bg_lin_home.png", "bg_lin_home.png"),
    ("bg_station_exit.png", "bg_station_exit.png"),
    ("bg_workbench.png", "bg_workbench.png"),
    ("bg_school_gate.png", "bg_school_gate.png"),
    ("bg_corridor.png", "bg_corridor.png"),
    ("bg_konbini.png", "bg_konbini.png"),
    ("bg_archive.png", "bg_archive.png"),
]

# 抠图产物 -> 正式立绘清单
CHARACTERS: list[tuple[str, str]] = [
    ("char_aqing_default.png", "char_aqing_default.png"),
    ("char_aqing_shaken.png", "char_aqing_shaken.png"),
    ("char_aqing_nervous.png", "char_aqing_nervous.png"),
    ("char_aqing_straighten.png", "char_aqing_straighten.png"),
    ("char_aqing_ending3.png", "char_aqing_ending3.png"),
    ("char_lin_guoping.png", "char_lin_guoping.png"),
    ("char_lin_xiaoman.png", "char_lin_xiaoman.png"),
    ("char_lin_xiaoman_child.png", "char_lin_xiaoman_child.png"),
    ("char_station_staff.png", "char_station_staff.png"),
]

# 物品（历史资源，源样张已抠图）
ITEMS: list[tuple[str, str]] = [
    ("obj_umbrella_broken.png", "obj_umbrella_broken.png"),
]


def process_background(src: Path, dst: Path) -> None:
    img = Image.open(src).convert("RGB")
    w, h = img.size
    target_h = round(w * 9 / 16)
    if target_h > h:
        raise ValueError(f"{src.name} 高度不足以裁切为 16:9：{w}x{h}")
    cropped = img.crop((0, 0, w, target_h))
    resized = cropped.resize(BG_SIZE, Image.Resampling.LANCZOS)
    dst.parent.mkdir(parents=True, exist_ok=True)
    resized.save(dst, format="PNG")
    print(f"[bg] {src.name} -> {dst.relative_to(ROOT)} {resized.size}")


def process_transparent(src: Path, dst: Path) -> None:
    img = Image.open(src)
    if img.mode != "RGBA":
        raise ValueError(
            f"{src.name} 不是 RGBA 透明图（实际 {img.mode}），"
            "请先执行 AI matting 抠图到 matted/，再运行本脚本"
        )
    dst.parent.mkdir(parents=True, exist_ok=True)
    img.save(dst, format="PNG")
    print(f"[png] {src.name} -> {dst.relative_to(ROOT)} {img.size}")


def process_list(
    entries: list[tuple[str, str]],
    source_dir: Path,
    target_dir: Path,
    processor,
    label: str,
) -> None:
    missing = [src_name for src_name, _ in entries if not (source_dir / src_name).exists()]
    if missing:
        raise FileNotFoundError(
            f"{label} 缺少源文件（立绘请先跑 AI matting 到 {MATTED.relative_to(ROOT)}）：{missing}"
        )
    for src_name, dst_name in entries:
        processor(source_dir / src_name, target_dir / dst_name)


def main() -> None:
    import argparse

    parser = argparse.ArgumentParser(description="样张正式化")
    parser.add_argument(
        "--only",
        choices=["bg", "char", "items"],
        help="只处理指定类别（默认全部）",
    )
    args = parser.parse_args()

    if args.only in (None, "bg"):
        process_list(BACKGROUNDS, SAMPLES, IMAGES / "bg", process_background, "背景样张")
    if args.only in (None, "char"):
        process_list(CHARACTERS, MATTED, IMAGES / "char", process_transparent, "立绘")
    if args.only in (None, "items"):
        process_list(ITEMS, MATTED, IMAGES / "obj", process_transparent, "物品")


if __name__ == "__main__":
    main()
