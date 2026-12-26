"""正式资源体积优化：PNG -> WebP。

用法：python scripts/optimize_assets.py
输入：assets/images/ 下已接入的 PNG
输出：同目录同名 .webp，并删除原 PNG（样张仍保留在 assets/samples/ 可追溯）

规则：
- 背景（RGB）：有损 quality=82，油画质感知觉无损
- 立绘/物品（RGBA）：有损 quality=96 + method=6，优先保住发丝、衣料纹理和透明边缘
- 转换后校验尺寸与透明通道一致，防止静默劣化
"""

from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
IMAGES = ROOT / "assets" / "images"

BG_QUALITY = 82
RGBA_QUALITY = 96


def convert(src: Path) -> Path:
    img = Image.open(src)
    dst = src.with_suffix(".webp")
    before_size = src.stat().st_size

    if img.mode == "RGB":
        quality = BG_QUALITY
        img.save(dst, format="WEBP", quality=quality, method=6)
    elif img.mode == "RGBA":
        quality = RGBA_QUALITY
        img.save(dst, format="WEBP", quality=quality, method=6, exact=False)
    else:
        raise ValueError(f"{src.name}: 未预期的图片模式 {img.mode}")

    # 校验：尺寸一致；RGBA 源转换后必须仍带透明通道
    check = Image.open(dst)
    if check.size != img.size:
        raise ValueError(f"{src.name}: 转换后尺寸变化 {img.size} -> {check.size}")
    if img.mode == "RGBA" and check.mode != "RGBA":
        raise ValueError(f"{src.name}: 透明图转换后丢失 alpha 通道（{check.mode}）")

    after_size = dst.stat().st_size
    src.unlink()
    print(
        f"[webp] {src.relative_to(ROOT)} -> {dst.relative_to(ROOT)} "
        f"q={quality} {before_size:,}B -> {after_size:,}B "
        f"({after_size / before_size:.0%})"
    )
    return dst


def main() -> None:
    pngs = sorted(IMAGES.rglob("*.png"))
    if not pngs:
        print("assets/images 下没有待转换的 PNG")
        return
    for src in pngs:
        convert(src)


if __name__ == "__main__":
    main()
