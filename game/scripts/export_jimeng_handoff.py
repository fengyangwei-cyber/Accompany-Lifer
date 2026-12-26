"""从制作源文档导出即梦 AI 可直接复制/查看的交接包。

输入：
  docs/03_production/cg/第一案_偏向你的伞_CG分镜与提示词_v1.0.md
  docs/03_production/cg/序章_雨夜旧物_开场分镜_v0.1.md
  docs/03_production/cg/seedance_shotlist_第一案_v1.0.json

输出：
  deliverables/即梦AI视频制作交接包/
"""

from __future__ import annotations

import json
import re
import shutil
from pathlib import Path

from docx import Document
from docx.enum.table import WD_CELL_VERTICAL_ALIGNMENT, WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Inches, Pt, RGBColor
from PIL import Image


ROOT = Path(__file__).resolve().parents[1]
CG_DIR = ROOT / "docs" / "03_production" / "cg"
CASE_MD = CG_DIR / "第一案_偏向你的伞_CG分镜与提示词_v1.0.md"
PROLOGUE_MD = CG_DIR / "序章_雨夜旧物_开场分镜_v0.1.md"
SHOTLIST_JSON = CG_DIR / "seedance_shotlist_第一案_v1.0.json"
OUT_DIR = ROOT / "deliverables" / "即梦AI视频制作交接包"
REFERENCE_DIR_NAME = "参考图片_按序号上传"

# 交接包内使用简短中文文件名，制作人员不必再去仓库目录里寻找素材。
JIMENG_REFERENCES = {
    "lin_guoping": {
        "file": "01_林国平_脸与服装.png",
        "source": "assets/samples/matted/char_lin_guoping.png",
    },
    "lin_xiaoman_adult": {
        "file": "02_成年林小满.png",
        "source": "assets/samples/matted/char_lin_xiaoman.png",
    },
    "station_staff": {
        "file": "03_站务员.png",
        "source": "assets/samples/matted/char_station_staff.png",
    },
    "umbrella_broken": {
        "file": "04_藏青旧伞_断骨.png",
        "source": "assets/samples/matted/obj_umbrella_broken.png",
    },
    "station_exit": {
        "file": "05_南站3号出口_雨夜.png",
        "source": "assets/images/bg/bg_station_exit.webp",
    },
    "konbini": {
        "file": "06_南站便利店_雨夜.png",
        "source": "assets/images/bg/bg_konbini.webp",
    },
    "office_night": {
        "file": "07_事务所_雨夜.png",
        "source": "assets/images/bg/bg_office_night.webp",
    },
}


def split_sections(markdown: str) -> list[tuple[str, str]]:
    parts = re.split(r"(?m)^## ", markdown)
    sections: list[tuple[str, str]] = []
    for part in parts[1:]:
        heading, _, body = part.partition("\n")
        sections.append((heading.strip(), body))
    return sections


def extract_prompt(body: str) -> str:
    match = re.search(r"```text\s*\n(.*?)\n```", body, flags=re.S)
    if not match:
        raise ValueError("未找到 text 提示词代码块")
    return match.group(1).strip()


def add_cjk_font(run, name: str = "Microsoft YaHei") -> None:
    run.font.name = name
    run._element.rPr.rFonts.set(qn("w:eastAsia"), name)


def shade_paragraph(paragraph, fill: str) -> None:
    p_pr = paragraph._p.get_or_add_pPr()
    shd = p_pr.find(qn("w:shd"))
    if shd is None:
        shd = OxmlElement("w:shd")
        p_pr.append(shd)
    shd.set(qn("w:fill"), fill)


def set_cell_shading(cell, fill: str) -> None:
    tc_pr = cell._tc.get_or_add_tcPr()
    shd = tc_pr.find(qn("w:shd"))
    if shd is None:
        shd = OxmlElement("w:shd")
        tc_pr.append(shd)
    shd.set(qn("w:fill"), fill)


def set_cell_margins(cell, top: int = 90, start: int = 110, bottom: int = 90, end: int = 110) -> None:
    tc = cell._tc
    tc_pr = tc.get_or_add_tcPr()
    tc_mar = tc_pr.first_child_found_in("w:tcMar")
    if tc_mar is None:
        tc_mar = OxmlElement("w:tcMar")
        tc_pr.append(tc_mar)
    for margin, value in (("top", top), ("start", start), ("bottom", bottom), ("end", end)):
        node = tc_mar.find(qn(f"w:{margin}"))
        if node is None:
            node = OxmlElement(f"w:{margin}")
            tc_mar.append(node)
        node.set(qn("w:w"), str(value))
        node.set(qn("w:type"), "dxa")


def set_repeat_table_header(row) -> None:
    tr_pr = row._tr.get_or_add_trPr()
    tbl_header = OxmlElement("w:tblHeader")
    tbl_header.set(qn("w:val"), "true")
    tr_pr.append(tbl_header)


def set_row_cant_split(row) -> None:
    tr_pr = row._tr.get_or_add_trPr()
    cant_split = OxmlElement("w:cantSplit")
    tr_pr.append(cant_split)


def add_page_number(paragraph) -> None:
    paragraph.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = paragraph.add_run()
    begin = OxmlElement("w:fldChar")
    begin.set(qn("w:fldCharType"), "begin")
    instr = OxmlElement("w:instrText")
    instr.set(qn("xml:space"), "preserve")
    instr.text = " PAGE "
    end = OxmlElement("w:fldChar")
    end.set(qn("w:fldCharType"), "end")
    run._r.extend([begin, instr, end])


def set_table_borders(table, color: str = "D9D9D9") -> None:
    tbl_pr = table._tbl.tblPr
    borders = tbl_pr.first_child_found_in("w:tblBorders")
    if borders is None:
        borders = OxmlElement("w:tblBorders")
        tbl_pr.append(borders)
    for edge in ("top", "left", "bottom", "right", "insideH", "insideV"):
        el = OxmlElement(f"w:{edge}")
        el.set(qn("w:val"), "single")
        el.set(qn("w:sz"), "4")
        el.set(qn("w:space"), "0")
        el.set(qn("w:color"), color)
        borders.append(el)


def add_table(doc: Document, headers: list[str], rows: list[list[str]], widths: list[float] | None = None):
    table = doc.add_table(rows=1, cols=len(headers))
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    set_table_borders(table)
    header_row = table.rows[0]
    set_repeat_table_header(header_row)
    set_row_cant_split(header_row)
    for index, text in enumerate(headers):
        cell = header_row.cells[index]
        set_cell_shading(cell, "1F4E79")
        set_cell_margins(cell)
        cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
        p = cell.paragraphs[0]
        p.paragraph_format.space_after = Pt(0)
        run = p.add_run(text)
        add_cjk_font(run)
        run.font.size = Pt(9.5)
        run.font.bold = True
        run.font.color.rgb = RGBColor(255, 255, 255)
    for row_index, row_data in enumerate(rows):
        row = table.add_row()
        set_row_cant_split(row)
        cells = row.cells
        for col_index, text in enumerate(row_data):
            cell = cells[col_index]
            set_cell_margins(cell)
            if row_index % 2 == 1:
                set_cell_shading(cell, "F5F7FA")
            p = cell.paragraphs[0]
            p.paragraph_format.space_after = Pt(0)
            p.paragraph_format.line_spacing = 1.05
            run = p.add_run(text)
            add_cjk_font(run)
            run.font.size = Pt(9)
    if widths:
        for row in table.rows:
            for index, width in enumerate(widths):
                row.cells[index].width = Inches(width)
    return table


def add_prompt_block(doc: Document, prompt: str) -> None:
    paragraph = doc.add_paragraph()
    paragraph.paragraph_format.left_indent = Inches(0.12)
    paragraph.paragraph_format.right_indent = Inches(0.12)
    paragraph.paragraph_format.space_before = Pt(4)
    paragraph.paragraph_format.space_after = Pt(10)
    paragraph.paragraph_format.line_spacing = 1.05
    shade_paragraph(paragraph, "F5F3EF")
    run = paragraph.add_run(prompt)
    add_cjk_font(run)
    run.font.size = Pt(9)


def write_text(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8-sig")


def prepare_reference_images() -> None:
    reference_dir = OUT_DIR / REFERENCE_DIR_NAME
    reference_dir.mkdir(parents=True, exist_ok=True)
    for item in JIMENG_REFERENCES.values():
        source = ROOT / item["source"]
        target = reference_dir / item["file"]
        if not source.exists():
            raise FileNotFoundError(f"缺少即梦参考图源文件：{source}")
        if source.suffix.lower() == ".png":
            shutil.copy2(source, target)
        else:
            # WebP 在部分移动端上传入口兼容性不稳定，交接包统一提供 PNG。
            with Image.open(source) as image:
                image.convert("RGB").save(target, format="PNG", optimize=True)


def main() -> None:
    case_markdown = CASE_MD.read_text(encoding="utf-8")
    prologue_markdown = PROLOGUE_MD.read_text(encoding="utf-8")
    shotlist = json.loads(SHOTLIST_JSON.read_text(encoding="utf-8"))
    case_sections = split_sections(case_markdown)
    prologue_sections = split_sections(prologue_markdown)

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    txt_dir = OUT_DIR / "TXT_逐镜头提示词"
    case_txt_dir = txt_dir / "第一案CG"
    prologue_txt_dir = txt_dir / "世界观序章"
    case_txt_dir.mkdir(parents=True, exist_ok=True)
    prologue_txt_dir.mkdir(parents=True, exist_ok=True)
    prepare_reference_images()

    case_items: list[dict] = []
    for shot in shotlist["shots"]:
        short_title = shot["title"]
        number = shot["id"].split("_s")[1][:2]
        section = next(
            ((heading, body) for heading, body in case_sections if heading.startswith(f"S{number}｜")),
            None,
        )
        if section is None:
            raise ValueError(f"未找到镜头章节：{shot['id']} / {short_title}")
        prompt = extract_prompt(section[1])
        refs = [
            f"{REFERENCE_DIR_NAME}/{JIMENG_REFERENCES[key]['file']}"
            for key in shot["references"]
        ]
        negative = "，".join(shotlist["global_negative_prompt"])
        file_name = f"第一案_S{number}_{short_title}.txt"
        special_note = "；".join(shot.get("continuity", []))
        if "lin_guoping" in shot["references"]:
            special_note += (
                "\n林国平立绘参考含拐杖和折叠伞，只能参考脸、体型和衣服；"
                "南站 CG 中不得出现拐杖或折叠伞。"
            )
        text = (
            "即梦 AI 直接复制提示词\n"
            f"{shot['title']}｜建议时长 {shot['duration_sec']} 秒｜主版 16:9｜手机版另生成 9:16\n\n"
            "使用步骤\n"
            "1. 在即梦中新建视频；16:9 主版与 9:16 手机版分别生成，不要从横屏直接裁竖屏。\n"
            f"2. 按下面顺序上传参考图：{'；'.join(f'{i + 1}. {ref}' for i, ref in enumerate(refs))}。\n"
            "3. 复制【正向提示词】下面的全部文字到即梦输入框。\n"
            "4. 若界面有独立负面提示词框，复制【补充负面提示词】；没有则不用管，正向提示词结尾已经包含主要禁止项。\n"
            "5. 先生成 2～3 版，再按交接文档的验收清单挑选。\n\n"
            "特别注意\n"
            f"{special_note}\n\n"
            "【正向提示词】\n"
            f"{prompt}\n\n"
            "【补充负面提示词】\n"
            f"{negative}\n"
        )
        write_text(case_txt_dir / file_name, text)
        case_items.append({**shot, "prompt": prompt, "refs": refs, "txt_file": file_name})

    prologue_items: list[dict] = []
    for heading, body in prologue_sections:
        match = re.match(r"(P\d+)｜(.+)", heading)
        if not match:
            continue
        code = re.search(r"```text\s*\n(.*?)\n```", body, flags=re.S)
        if not code:
            continue
        prompt = code.group(1).strip()
        code_id, title = match.groups()
        duration_match = re.search(r"\*\*时长\*\*：(\d+) 秒", body)
        duration = duration_match.group(1) if duration_match else "6"
        if code_id == "P02":
            duration = "12"
        file_name = f"序章_{code_id}_{title}.txt"
        text = (
            "即梦 AI 直接复制提示词\n"
            f"{title}｜建议时长 {duration} 秒｜主版 16:9\n\n"
            "参考图\n"
            f"{REFERENCE_DIR_NAME}/{JIMENG_REFERENCES['office_night']['file']}\n\n"
            "使用说明\n"
            "这是无字幕净画面提示词。旧钟台词由游戏或剪辑软件叠加，不要让即梦生成中文口型。\n"
            "若平台有独立负面提示词框，可复制：字幕，水印，Logo，乱码文字，恐怖表情，夸张卡通眼睛，3D渲染，画风突变，镜头抖动。\n\n"
            "【正向提示词】\n"
            f"{prompt}\n"
        )
        write_text(prologue_txt_dir / file_name, text)
        prologue_items.append(
            {
                "id": code_id,
                "title": title,
                "duration": duration,
                "prompt": prompt,
                "txt_file": file_name,
            }
        )

    usage = (
        "《万物告白事务所》即梦 AI 视频制作交接包\n"
        "==================================================\n\n"
        "即梦不读取 Markdown 或 JSON。下面这些 TXT 和 Word 文件是给制作人员查看、复制使用的，"
        "不是上传给即梦当素材。真正需要上传给即梦的是角色/场景参考图片，文字则粘贴到提示词框。\n\n"
        "文件结构\n"
        "1. 万物告白事务所_即梦AI视频制作交接方案.docx：完整制作说明、风格、画幅、镜头表和全部提示词。\n"
        "2. TXT_逐镜头提示词：每个镜头一个纯文本文件，打开后直接复制【正向提示词】。\n"
        "3. 全部提示词_纯文本合集.txt：手机上可以只打开这一个文件，按镜头依次复制。\n\n"
        f"4. {REFERENCE_DIR_NAME}：本片需要的七张参考图片，已统一转成 PNG 并编号。\n\n"
        "推荐操作\n"
        "1. 打开即梦，选择视频生成/图生视频。\n"
        "2. 先按 TXT 中列出的顺序上传参考图；透明 PNG 若平台不接受，先放到浅灰米色中性底上。\n"
        "3. 粘贴【正向提示词】，严格按建议时长生成 5～12 秒单镜头。\n"
        "4. 16:9 和 9:16 分别生成；横屏是母版，竖屏要重新构图。\n"
        "5. 先生成每镜 2～3 版，再挑人物不换脸、手部正确、雨向一致、旧伞破损连续的一版。\n"
        "6. 成片不要带字幕、水印、Logo或配乐；字幕与最终声音在游戏/剪辑软件里叠加。\n\n"
        "最容易出错的连续性\n"
        "- 林国平参考立绘带拐杖和折叠伞，只能参考脸、体型、灰褐夹克；南站事故 CG 中不出现拐杖。\n"
        "- 南站事故后旧伞主伞骨折断，后续镜头一直保持折断，不能自动变完好。\n"
        "- 小满不是拉着行李箱离开；她是把箱子推到父亲身边挡风后，自己跑去找站务员和买毛巾热水。\n"
        "- 真相 CG 只表现南站事实，不提前表现结局三的和解；结局定格图以后再单独做。\n"
    )
    write_text(txt_dir / "00_即梦AI使用说明.txt", usage)

    combined = [usage, "\n", "第一案 CG：逐镜头纯文本提示词\n", "=" * 50, "\n"]
    for item in case_items:
        refs = "\n".join(f"参考图 {index + 1}：{ref}" for index, ref in enumerate(item["refs"]))
        combined.extend(
            [
                "\n\n",
                f"{item['title']}｜{item['duration_sec']} 秒\n",
                refs + "\n\n",
                "【正向提示词】\n",
                item["prompt"] + "\n\n",
                "【补充负面提示词】\n",
                "，".join(shotlist["global_negative_prompt"]) + "\n",
            ]
        )
    combined.extend(["\n\n", "世界观序章：逐镜头纯文本提示词\n", "=" * 50, "\n"])
    for item in prologue_items:
        combined.extend(
            [
                "\n\n",
                f"{item['title']}｜{item['duration']} 秒\n",
                f"参考图：{REFERENCE_DIR_NAME}/{JIMENG_REFERENCES['office_night']['file']}\n\n",
                "【正向提示词】\n",
                item["prompt"] + "\n",
            ]
        )
    write_text(txt_dir / "全部提示词_纯文本合集.txt", "".join(combined))

    doc = Document()
    section = doc.sections[0]
    section.top_margin = Inches(0.8)
    section.bottom_margin = Inches(0.8)
    section.left_margin = Inches(0.85)
    section.right_margin = Inches(0.85)

    styles = doc.styles
    for style_name in ("Normal", "Title", "Subtitle", "Heading 1", "Heading 2", "Heading 3"):
        style = styles[style_name]
        style.font.name = "Microsoft YaHei"
        style._element.rPr.rFonts.set(qn("w:eastAsia"), "Microsoft YaHei")
        style.font.color.rgb = RGBColor(0, 0, 0)
    styles["Normal"].font.size = Pt(10.5)
    styles["Normal"].paragraph_format.line_spacing = 1.1
    styles["Normal"].paragraph_format.space_after = Pt(6)
    styles["Title"].font.size = Pt(18)
    styles["Title"].font.bold = True
    styles["Subtitle"].font.size = Pt(11)
    styles["Subtitle"].font.color.rgb = RGBColor(80, 80, 80)
    styles["Heading 1"].font.size = Pt(15)
    styles["Heading 1"].font.bold = True
    styles["Heading 2"].font.size = Pt(12.5)
    styles["Heading 2"].font.bold = True
    for border in styles["Title"].element.xpath("./w:pPr/w:pBdr/w:bottom"):
        border.set(qn("w:val"), "nil")

    footer_p = section.footer.paragraphs[0]
    add_page_number(footer_p)
    doc.core_properties.title = "万物告白事务所即梦AI视频制作交接方案"
    doc.core_properties.subject = "第一案《偏向你的伞》CG与世界观序章"
    doc.core_properties.author = "万物告白事务所项目组"
    doc.core_properties.comments = ""

    doc.add_paragraph("万物告白事务所\n即梦 AI 视频制作交接方案", style="Title")
    doc.add_paragraph("第一案《偏向你的伞》章节真相 CG 与世界观序章", style="Subtitle")
    intro = doc.add_paragraph()
    intro.add_run(
        "这份方案给即梦 AI 制作用。即梦不读取本文档本身：实际生成时上传角色和场景参考图，再把本方案中的【正向提示词】粘贴进提示词框。"
        "制作目标不是做炫技大片，而是用克制的动作把“她不是走了，她跑回来救父亲”讲清楚。"
    )

    doc.add_heading("一、使用方式", level=1)
    for index, text in enumerate(
        [
            "在即梦选择视频生成或图生视频，先按每个镜头列出的顺序上传参考图。人物图只用于锁定五官、年龄、体型和服装。",
            "复制对应 TXT 中的【正向提示词】。若界面有单独负面提示词框，再复制【补充负面提示词】；没有就不填，正向提示词末尾已有主要禁止项。",
            "16:9、1920×1080 是横屏母版；手机端 9:16、1080×1920 要单独生成或重新构图，不能直接裁横屏。每镜建议按表中时长独立生成。",
            "先生成 2～3 个候选，选择没有换脸、手指正确、雨向一致、服装连续的一版。成片不要烧录字幕、水印、Logo和配乐。",
            "第一案真相 CG 放在游戏第四场完整还原成功后、现实行动选择之前。它只表现南站事实，不替玩家提前选择结局。",
        ],
        start=1,
    ):
        p = doc.add_paragraph()
        p.paragraph_format.left_indent = Inches(0.18)
        p.paragraph_format.first_line_indent = Inches(-0.18)
        p.add_run(f"{index}. {text}")

    doc.add_heading("二、统一画面规格", level=1)
    add_table(
        doc,
        ["项目", "横屏母版", "手机竖屏", "说明"],
        [
            ["画幅", "16:9", "9:16", "竖屏单独重构，不直接裁切"],
            ["分辨率", "1920×1080 起", "1080×1920", "平台支持时可生成更高母版"],
            ["帧率", "24 fps", "24 fps", "整段帧率统一"],
            ["单镜时长", "5～12 秒", "5～12 秒", "本片六镜合计约 48 秒"],
            ["文字与标识", "无字幕、水印、Logo", "同左", "字幕与片名由游戏或剪辑软件叠加"],
            ["声音", "可生成环境/动作音", "同左", "不要让配乐盖住后续游戏混音；最终可换成独立音轨"],
        ],
        widths=[1.1, 1.55, 1.35, 2.8],
    )

    doc.add_heading("三、统一画风与负面约束", level=1)
    doc.add_paragraph(
        "画风锁定为原创手绘水彩与细钢笔线稿、旧纸纤维颗粒、低饱和电影分镜、真实克制表演。"
        "不是 3D，不是写实照片，不是日式赛璐璐，不出现塑料皮肤、过度磨皮或高饱和霓虹。"
    )
    doc.add_paragraph("若即梦提供独立负面提示词输入，优先复制下面这段：")
    add_prompt_block(doc, "，".join(shotlist["global_negative_prompt"]))

    doc.add_heading("四、角色与参考图", level=1)
    add_table(
        doc,
        ["角色/场景", "参考文件", "必须锁定", "注意"],
        [
            ["林国平", f"{REFERENCE_DIR_NAME}/\n{JIMENG_REFERENCES['lin_guoping']['file']}", "花白短发、皱纹、灰褐旧夹克、浅色旧衬衫、缓慢动作", "参考图有拐杖与折叠伞，只能参考脸、体型和衣服；事故 CG 中不出现拐杖"],
            ["成年林小满", f"{REFERENCE_DIR_NAME}/\n{JIMENG_REFERENCES['lin_xiaoman_adult']['file']}", "黑色低马尾、米色旧风衣、深绿色高领、疲惫清秀", "南站当晚被雨打湿，不换成干爽新衣"],
            ["站务员", f"{REFERENCE_DIR_NAME}/\n{JIMENG_REFERENCES['station_staff']['file']}", "深色制服、反光背心、对讲机", "只作辅助人物，不抢父女戏"],
            ["旧伞", f"{REFERENCE_DIR_NAME}/\n{JIMENG_REFERENCES['umbrella_broken']['file']}", "藏青色旧长柄伞，主伞骨折断", "折断后所有镜头持续保持折断，不能自动恢复"],
            ["南站出口", f"{REFERENCE_DIR_NAME}/\n{JIMENG_REFERENCES['station_exit']['file']}", "冷蓝、雨夜、湿地反光", "避免生成清晰大段招牌文字"],
            ["便利店", f"{REFERENCE_DIR_NAME}/\n{JIMENG_REFERENCES['konbini']['file']}", "冷蓝雨夜中唯一微暖生活光", "货架与包装避开清晰品牌文字"],
            ["事务所雨夜", f"{REFERENCE_DIR_NAME}/\n{JIMENG_REFERENCES['office_night']['file']}", "暖黄台灯、旧木工作台、窗外夜雨", "用于序章，保持挂钟、工具墙与伞架位置稳定"],
        ],
        widths=[1.0, 2.0, 1.65, 2.15],
    )
    doc.add_paragraph(
        "参考图若为透明 PNG，而即梦界面无法直接上传或出现黑底，先把角色放到统一浅灰米色背景上再生成；"
        "林国平建议另裁一张只保留头肩与服装的参考图，彻底排除拐杖和折叠伞的干扰。"
    )

    doc.add_heading("五、第一案章节真相 CG", level=1)
    doc.add_paragraph(
        "片名建议为《她不是走了》，约 48 秒，六镜。叙事因果是：老林提前等待并滑倒；阿倾只听见滚轮远去，误以为小满离开；"
        "真实情况是小满冲到父亲身边，把箱子推到他旁边挡风，再跑去找站务员、进便利店买毛巾和热水，最后折返按住他的膝盖。"
        "结尾停在事实被看见，不演成已经完成和解。"
    )
    add_table(
        doc,
        ["镜头", "时长", "核心画面", "运镜与观看方式"],
        [[f"{item['title']}", f"{item['duration_sec']} 秒", item["visual_beat"], item["camera"]] for item in case_items],
        widths=[1.15, 0.65, 3.25, 1.75],
    )

    for index, item in enumerate(case_items, start=1):
        shot_heading = doc.add_heading(f"{index}. {item['title']}｜{item['duration_sec']} 秒", level=2)
        shot_heading.paragraph_format.page_break_before = True
        add_table(
            doc,
            ["项目", "内容"],
            [
                ["参考图顺序", "；".join(f"{i + 1}. {ref}" for i, ref in enumerate(item["refs"]))],
                ["运镜", item["camera"]],
                ["连续性", "；".join(item["continuity"])],
                ["对应纯文本", f"TXT_逐镜头提示词/第一案CG/{item['txt_file']}"],
            ],
            widths=[1.25, 5.55],
        )
        prompt_label = doc.add_paragraph("正向提示词")
        prompt_label.paragraph_format.keep_with_next = True
        add_prompt_block(doc, item["prompt"])

    prologue_heading = doc.add_heading("六、世界观序章视频方案", level=1)
    prologue_heading.paragraph_format.page_break_before = True
    doc.add_paragraph(
        "序章建议控制在 20～30 秒，先让玩家经历“旧物会说话”，不要一次讲完所有设定。"
        "当前只制作了视频方案，尚未写入正式剧情。旧钟台词建议由游戏或剪辑软件叠加，不要求即梦生成中文口型。"
    )
    add_prompt_block(
        doc,
        "游戏内旧钟对白草案\n老挂钟：灯先别关。\n主理人：你今天不是只管报时？\n"
        "老挂钟：……窗没关严。她每次忘带伞，都是这个声音。\n主理人：你说的是哪位客人？\n"
        "老挂钟：算了。我只记得晴天。",
    )
    for item in prologue_items:
        prologue_item_heading = doc.add_heading(
            f"{item['id']}｜{item['title']}｜{item['duration']} 秒", level=2
        )
        if item["id"] == "P03":
            prologue_item_heading.paragraph_format.page_break_before = True
        prompt_label = doc.add_paragraph("正向提示词")
        prompt_label.paragraph_format.keep_with_next = True
        add_prompt_block(doc, item["prompt"])

    doc.add_heading("七、验收清单", level=1)
    for text in [
        "人物五官与参考一致，没有换脸、串脸、多指、手掌融化或多余肢体。",
        "老林服装、年龄、体型跨镜一致；事故 CG 中没有拐杖。旧伞在 S02 后始终折断。",
        "小满服装与湿发连续，米色风衣被雨打湿；她不是拉箱子离开，而是把箱子推去挡风后跑开求助。",
        "雨向、雨量、地面反射、站厅冷光和便利店微暖光在相邻镜头中连续。",
        "毛巾、热水、便利店门铃、站务员都是真实可理解的行动线索，不突然出现或消失。",
        "画面无字幕、水印、Logo、乱码文字、平台片尾；情绪不过度表演。",
        "S06 结束在两人互相依靠离开、父亲仍抱着断伞，不出现修好的伞、拥抱和解或真实结局三画面。",
        "横屏与竖屏都单独观看；脸、手、毛巾和断伞没有被画面边缘切掉。",
    ]:
        doc.add_paragraph(text, style="List Bullet")

    doc.add_heading("八、最终回传命名", level=1)
    add_table(
        doc,
        ["类型", "命名示例", "交付要求"],
        [
            ["横屏成片", "case01_s01_wait_16x9_1080p.mp4", "六镜同名连续编号，24fps，无字幕水印"],
            ["竖屏成片", "case01_s01_wait_9x16_1080p.mp4", "单独重构版，不是横屏裁切"],
            ["首帧海报", "case01_s01_wait_16x9_1080p.webp", "与成片同编号，挑人物脸清晰的一帧"],
            ["候选工程", "case01_s01_wait_candidate01", "保留生成平台工程/种子，不入游戏仓库"],
        ],
        widths=[1.2, 3.25, 2.35],
    )

    output_docx = OUT_DIR / "万物告白事务所_即梦AI视频制作交接方案.docx"
    doc.save(output_docx)

    print(f"[txt] {len(case_items)} 个第一案镜头")
    print(f"[txt] {len(prologue_items)} 个序章镜头")
    print(f"[docx] {output_docx.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
