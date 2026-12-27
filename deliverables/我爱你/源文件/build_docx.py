from __future__ import annotations

import re
import sys
from pathlib import Path

from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.table import WD_CELL_VERTICAL_ALIGNMENT, WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK, WD_LINE_SPACING
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Inches, Pt, RGBColor


INK = "172B43"
BLUE = "203D5A"
BLUE_2 = "426683"
AMBER = "C8753F"
GOLD = "E8B77D"
CREAM = "F8F3EB"
PAPER_BLUE = "EDF3F7"
PALE = "F5F8FA"
MUTED = "627080"
LINE = "D8E0E6"
WHITE = "FFFFFF"
FONT_CJK = "Microsoft YaHei"
FONT_LATIN = "Aptos"


def rgb(value: str) -> RGBColor:
    return RGBColor.from_string(value)


def set_font(run, *, name=FONT_CJK, size=None, bold=None, color=None, italic=None):
    run.font.name = name
    run._element.rPr.rFonts.set(qn("w:eastAsia"), name)
    if size is not None:
        run.font.size = Pt(size)
    if bold is not None:
        run.bold = bold
    if color:
        run.font.color.rgb = rgb(color)
    if italic is not None:
        run.italic = italic


def shade(cell, color: str):
    tc_pr = cell._tc.get_or_add_tcPr()
    shd = tc_pr.find(qn("w:shd"))
    if shd is None:
        shd = OxmlElement("w:shd")
        tc_pr.append(shd)
    shd.set(qn("w:fill"), color)
    shd.set(qn("w:val"), "clear")


def set_cell_margin(cell, top=120, start=160, bottom=120, end=160):
    tc = cell._tc
    tc_pr = tc.get_or_add_tcPr()
    tc_mar = tc_pr.first_child_found_in("w:tcMar")
    if tc_mar is None:
        tc_mar = OxmlElement("w:tcMar")
        tc_pr.append(tc_mar)
    for side, value in (("top", top), ("start", start), ("bottom", bottom), ("end", end)):
        node = tc_mar.find(qn(f"w:{side}"))
        if node is None:
            node = OxmlElement(f"w:{side}")
            tc_mar.append(node)
        node.set(qn("w:w"), str(value))
        node.set(qn("w:type"), "dxa")


def set_cell_border(cell, **kwargs):
    tc_pr = cell._tc.get_or_add_tcPr()
    borders = tc_pr.first_child_found_in("w:tcBorders")
    if borders is None:
        borders = OxmlElement("w:tcBorders")
        tc_pr.append(borders)
    for edge in ("top", "start", "bottom", "end", "insideH", "insideV"):
        if edge not in kwargs:
            continue
        edge_data = kwargs.get(edge)
        tag = f"w:{edge}"
        element = borders.find(qn(tag))
        if element is None:
            element = OxmlElement(tag)
            borders.append(element)
        for key, value in edge_data.items():
            element.set(qn(f"w:{key}"), str(value))


def set_repeat_table_header(row):
    tr_pr = row._tr.get_or_add_trPr()
    tbl_header = OxmlElement("w:tblHeader")
    tbl_header.set(qn("w:val"), "true")
    tr_pr.append(tbl_header)


def keep_row_together(row):
    tr_pr = row._tr.get_or_add_trPr()
    cant_split = OxmlElement("w:cantSplit")
    tr_pr.append(cant_split)


def set_table_layout_fixed(table):
    tbl_pr = table._tbl.tblPr
    layout = tbl_pr.find(qn("w:tblLayout"))
    if layout is None:
        layout = OxmlElement("w:tblLayout")
        tbl_pr.append(layout)
    layout.set(qn("w:type"), "fixed")


def add_page_number(paragraph):
    run = paragraph.add_run()
    fld_char1 = OxmlElement("w:fldChar")
    fld_char1.set(qn("w:fldCharType"), "begin")
    instr_text = OxmlElement("w:instrText")
    instr_text.set(qn("xml:space"), "preserve")
    instr_text.text = " PAGE "
    fld_char2 = OxmlElement("w:fldChar")
    fld_char2.set(qn("w:fldCharType"), "end")
    run._r.extend([fld_char1, instr_text, fld_char2])
    set_font(run, size=8.5, color=MUTED)


def add_inline(paragraph, text: str, *, color=None, size=None, bold_color=None):
    parts = re.split(r"(\*\*.*?\*\*|`[^`]+`)", text)
    for part in parts:
        if not part:
            continue
        if part.startswith("`") and part.endswith("`"):
            run = paragraph.add_run(part[1:-1])
            set_font(run, name="Consolas", size=(size or 10.5) - 0.6, color=BLUE)
            continue
        is_bold = part.startswith("**") and part.endswith("**")
        value = part[2:-2] if is_bold else part
        run = paragraph.add_run(value)
        set_font(
            run,
            size=size,
            bold=is_bold or None,
            color=(bold_color or color) if is_bold else color,
        )


def add_bottom_border(paragraph, color=AMBER, size=16, space=4):
    p_pr = paragraph._p.get_or_add_pPr()
    p_bdr = OxmlElement("w:pBdr")
    bottom = OxmlElement("w:bottom")
    bottom.set(qn("w:val"), "single")
    bottom.set(qn("w:sz"), str(size))
    bottom.set(qn("w:space"), str(space))
    bottom.set(qn("w:color"), color)
    p_bdr.append(bottom)
    p_pr.append(p_bdr)


def add_callout(doc, lines):
    table = doc.add_table(rows=1, cols=1)
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    cell = table.cell(0, 0)
    keep_row_together(table.rows[0])
    cell.width = Cm(16.5)
    shade(cell, CREAM)
    set_cell_margin(cell, top=180, start=240, bottom=170, end=240)
    set_cell_border(
        cell,
        start={"val": "single", "sz": "22", "color": AMBER},
        top={"val": "nil"},
        bottom={"val": "nil"},
        end={"val": "nil"},
    )
    first = True
    for line in lines:
        p = cell.paragraphs[0] if first else cell.add_paragraph()
        first = False
        p.paragraph_format.space_after = Pt(4)
        p.paragraph_format.line_spacing = 1.35
        add_inline(p, line, color=INK, size=11, bold_color=INK)
    doc.add_paragraph().paragraph_format.space_after = Pt(0)


def add_bullet(doc, text: str, number: int | None = None):
    p = doc.add_paragraph()
    p.paragraph_format.keep_together = True
    p.paragraph_format.left_indent = Cm(0.7)
    p.paragraph_format.first_line_indent = Cm(-0.55)
    p.paragraph_format.space_after = Pt(5)
    p.paragraph_format.line_spacing = 1.32
    if number is None:
        lead = "•  "
        lead_color = AMBER
    else:
        lead = f"{number}.  "
        lead_color = AMBER
    run = p.add_run(lead)
    set_font(run, size=10.5, bold=True, color=lead_color)
    add_inline(p, text, color=INK, size=10.5)
    return p


def add_table(doc, rows):
    cols = len(rows[0])
    table = doc.add_table(rows=len(rows), cols=cols)
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    set_table_layout_fixed(table)
    widths = [Cm(16.4 / cols)] * cols
    if cols == 3:
        widths = [Cm(3.3), Cm(6.4), Cm(6.7)]
    elif cols == 2:
        widths = [Cm(5.0), Cm(11.4)]
    elif cols == 4:
        widths = [Cm(2.6), Cm(4.2), Cm(5.1), Cm(4.5)]
    for r_idx, row_values in enumerate(rows):
        row = table.rows[r_idx]
        keep_row_together(row)
        for c_idx, value in enumerate(row_values):
            cell = row.cells[c_idx]
            cell.width = widths[c_idx]
            cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER if r_idx == 0 else WD_CELL_VERTICAL_ALIGNMENT.TOP
            set_cell_margin(cell, top=70, start=120, bottom=70, end=120)
            shade(cell, BLUE if r_idx == 0 else (PALE if r_idx % 2 == 0 else WHITE))
            set_cell_border(
                cell,
                top={"val": "single", "sz": "4", "color": LINE},
                bottom={"val": "single", "sz": "4", "color": LINE},
                start={"val": "single", "sz": "4", "color": LINE},
                end={"val": "single", "sz": "4", "color": LINE},
            )
            p = cell.paragraphs[0]
            p.paragraph_format.space_after = Pt(0)
            p.paragraph_format.line_spacing = 1.25
            if r_idx < len(rows) - 1:
                p.paragraph_format.keep_with_next = True
            if r_idx == 0:
                run = p.add_run(value)
                set_font(run, size=9, bold=True, color=WHITE)
            else:
                add_inline(p, value, color=INK, size=8.8, bold_color=BLUE)
    set_repeat_table_header(table.rows[0])
    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(1)


def add_cover(doc, title, kind, kicker):
    section = doc.sections[0]
    section.different_first_page_header_footer = True
    hero = doc.add_table(rows=1, cols=1)
    hero.alignment = WD_TABLE_ALIGNMENT.CENTER
    hero.autofit = False
    cell = hero.cell(0, 0)
    cell.width = Cm(16.5)
    shade(cell, INK)
    set_cell_margin(cell, top=520, start=600, bottom=520, end=600)
    set_cell_border(
        cell,
        top={"val": "nil"}, bottom={"val": "nil"},
        start={"val": "nil"}, end={"val": "nil"},
    )
    p = cell.paragraphs[0]
    p.paragraph_format.space_after = Pt(24)
    run = p.add_run(kicker)
    set_font(run, size=10.5, bold=True, color=GOLD)
    p = cell.add_paragraph()
    p.paragraph_format.space_after = Pt(18)
    p.paragraph_format.line_spacing = 1.08
    run = p.add_run(title)
    set_font(run, size=30, bold=True, color=WHITE)
    p = cell.add_paragraph()
    p.paragraph_format.space_after = Pt(12)
    run = p.add_run(kind)
    set_font(run, size=13, color="C8D7E4")
    p = cell.add_paragraph()
    p.paragraph_format.space_before = Pt(28)
    p.paragraph_format.space_after = Pt(0)
    run = p.add_run("主题词    我爱你")
    set_font(run, size=10, bold=True, color=GOLD)
    spacer = doc.add_paragraph()
    spacer.paragraph_format.space_after = Pt(6)
    quote = doc.add_table(rows=1, cols=1)
    quote.alignment = WD_TABLE_ALIGNMENT.CENTER
    quote.autofit = False
    qc = quote.cell(0, 0)
    qc.width = Cm(16.5)
    shade(qc, CREAM)
    set_cell_margin(qc, top=330, start=440, bottom=330, end=440)
    set_cell_border(
        qc,
        start={"val": "single", "sz": "22", "color": AMBER},
        top={"val": "nil"}, bottom={"val": "nil"}, end={"val": "nil"},
    )
    p = qc.paragraphs[0]
    p.paragraph_format.space_after = Pt(4)
    p.paragraph_format.line_spacing = 1.55
    run = p.add_run("故事落幕之后，我依然在场。")
    set_font(run, size=16, bold=True, color=INK)
    p = qc.add_paragraph()
    p.paragraph_format.space_after = Pt(12)
    p.paragraph_format.line_spacing = 1.55
    run = p.add_run("The story ends. I’m still here.")
    set_font(run, size=16, bold=True, color=INK)
    p = qc.add_paragraph()
    p.paragraph_format.space_after = Pt(0)
    run = p.add_run("跨越虚拟与现实的 AI 伴侣")
    set_font(run, size=9.5, color=MUTED)
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    p.paragraph_format.space_before = Pt(18)
    run = p.add_run("STILL HERE · 鲸鲸在场\n可运行 Demo · 2026")
    set_font(run, size=9, color=MUTED)
    doc.add_page_break()


def setup_document(kind: str, title: str):
    doc = Document()
    props = doc.core_properties
    props.title = title
    props.subject = "STILL HERE · 鲸鲸在场，主题词“我爱你”"
    props.author = "STILL HERE · 鲸鲸在场"
    props.keywords = "STILL HERE,鲸鲸在场,共同故事,万物告白事务所,我爱你,互动叙事"
    props.comments = "面向产品体验与比赛评审的项目交付文档"
    section = doc.sections[0]
    section.page_width = Cm(21)
    section.page_height = Cm(29.7)
    section.top_margin = Cm(2.0)
    section.bottom_margin = Cm(1.8)
    section.left_margin = Cm(2.1)
    section.right_margin = Cm(2.1)
    section.header_distance = Cm(0.8)
    section.footer_distance = Cm(0.8)

    normal = doc.styles["Normal"]
    normal.font.name = FONT_LATIN
    normal._element.rPr.rFonts.set(qn("w:eastAsia"), FONT_CJK)
    normal.font.size = Pt(10.5)
    normal.font.color.rgb = rgb(INK)
    normal.paragraph_format.line_spacing = 1.30
    normal.paragraph_format.space_after = Pt(6)

    for style_name, size, color in (("Heading 1", 20, INK), ("Heading 2", 13.5, BLUE), ("Heading 3", 11.5, AMBER)):
        style = doc.styles[style_name]
        style.font.name = FONT_CJK
        style._element.rPr.rFonts.set(qn("w:eastAsia"), FONT_CJK)
        style.font.size = Pt(size)
        style.font.bold = True
        style.font.color.rgb = rgb(color)

    header = section.header
    hp = header.paragraphs[0]
    hp.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    hr = hp.add_run("STILL HERE · 鲸鲸在场    共同故事 · 我爱你")
    set_font(hr, size=8, color=MUTED)
    add_bottom_border(hp, color=LINE, size=5, space=5)

    footer = section.footer
    fp = footer.paragraphs[0]
    fp.alignment = WD_ALIGN_PARAGRAPH.LEFT
    fr = fp.add_run("STILL HERE · 鲸鲸在场")
    set_font(fr, size=8.5, color=MUTED)
    tab_run = fp.add_run("\t                                      ")
    set_font(tab_run, size=8.5, color=MUTED)
    add_page_number(fp)

    add_cover(
        doc,
        title,
        kind,
        "STILL HERE · 鲸鲸在场",
    )
    return doc


def parse_markdown(md_path: Path):
    lines = md_path.read_text(encoding="utf-8").splitlines()
    cover_title = lines[0][2:].strip()
    second_h1 = next(i for i in range(1, len(lines)) if lines[i].startswith("# "))
    return cover_title, lines[second_h1:]


def build(
    md_path: Path,
    out_path: Path,
    kind: str,
    footer_kind: str,
    break_titles: set[str],
    break_h2: set[str] | None = None,
):
    break_h2 = break_h2 or set()
    title, lines = parse_markdown(md_path)
    doc = setup_document(kind, title)
    i = 0
    first_h1 = True
    number_counter = 0
    while i < len(lines):
        raw = lines[i].strip()
        if not raw or raw == "---":
            i += 1
            number_counter = 0
            continue
        if raw.startswith("# "):
            if not first_h1:
                text = raw[2:].strip()
                if text in break_titles:
                    doc.add_page_break()
            first_h1 = False
            text = raw[2:].strip()
            p = doc.add_paragraph(style="Heading 1")
            p.paragraph_format.space_before = Pt(0)
            p.paragraph_format.space_after = Pt(13)
            add_bottom_border(p, color=AMBER, size=12, space=7)
            run = p.add_run(text)
            set_font(run, size=20, bold=True, color=INK)
            i += 1
            continue
        if raw.startswith("## "):
            text = raw[3:].strip()
            p = doc.add_paragraph(style="Heading 2")
            p.paragraph_format.space_before = Pt(8)
            p.paragraph_format.space_after = Pt(7)
            p.paragraph_format.keep_with_next = True
            if text in break_h2:
                p.paragraph_format.page_break_before = True
            run = p.add_run(text)
            set_font(run, size=13.5, bold=True, color=BLUE)
            i += 1
            continue
        if raw.startswith("### "):
            text = raw[4:].strip()
            p = doc.add_paragraph(style="Heading 3")
            p.paragraph_format.space_before = Pt(5)
            p.paragraph_format.space_after = Pt(5)
            run = p.add_run(text)
            set_font(run, size=11.5, bold=True, color=AMBER)
            i += 1
            continue
        if raw.startswith("|"):
            rows = []
            while i < len(lines) and lines[i].strip().startswith("|"):
                parts = [p.strip() for p in lines[i].strip().strip("|").split("|")]
                if not all(re.fullmatch(r":?-{3,}:?", p or "") for p in parts):
                    rows.append(parts)
                i += 1
            if rows:
                add_table(doc, rows)
            continue
        if raw.startswith(">"):
            quote_lines = []
            while i < len(lines) and (lines[i].strip().startswith(">") or not lines[i].strip()):
                value = lines[i].strip()
                if value.startswith(">"):
                    quoted = value[1:].strip()
                    if quoted:
                        quote_lines.append(quoted)
                i += 1
            if quote_lines:
                add_callout(doc, quote_lines)
            continue
        match = re.match(r"^([0-9]+)\.\s+(.*)$", raw)
        if match:
            items = []
            while i < len(lines):
                item_match = re.match(r"^([0-9]+)\.\s+(.*)$", lines[i].strip())
                if not item_match:
                    break
                items.append((int(item_match.group(1)), item_match.group(2)))
                i += 1
            for index, (number, text) in enumerate(items):
                paragraph = add_bullet(doc, text, number)
                if index < len(items) - 1:
                    paragraph.paragraph_format.keep_with_next = True
            continue
        if raw.startswith("- "):
            add_bullet(doc, raw[2:])
            i += 1
            continue
        p = doc.add_paragraph()
        p.paragraph_format.widow_control = True
        p.paragraph_format.keep_together = True
        add_inline(p, raw, color=INK, bold_color=BLUE)
        i += 1

    out_path.parent.mkdir(parents=True, exist_ok=True)
    doc.save(out_path)


if __name__ == "__main__":
    source_dir = Path(__file__).resolve().parent
    out_dir = source_dir.parent
    build(
        source_dir / "项目设计说明.md",
        out_dir / "STILL HERE_项目设计说明.docx",
        "项目设计说明",
        "项目设计说明",
        {"02  南站的雨，落到了你的窗台上","03  从第一次开店到最后一声晚安"},
        set(),
    )
    build(
        source_dir / "视频导演脚本_我爱你.md",
        out_dir / "我爱你_视频导演脚本.docx",
        "视频导演脚本与成片时间表",
        "视频导演脚本",
        {"02  一把伞和一盘棋","03  故事落幕之后"},
    )
