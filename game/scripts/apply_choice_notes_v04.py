"""一次性迁移脚本：选项提示清理 v0.4（删并保留 10 条）。

规则：
- 带变量/数值/结局编号的机制备注（visibleOptionNote 已过滤、玩家看不到）原样保留，作为策划注记；
- 玩家可见的 note 默认删除；
- 仅保留 10 条：序章探索氛围 3、A 线“想象”画面 3、B 线提问条件 1、第四场还原操作 3，
  其中 3 条改写为中性操作/画面句，不预告后果与主题；
- 幂等可重跑；保持 2 空格缩进、ensure_ascii=False、CRLF 与末尾换行。
"""

from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCENE_DIR = ROOT / "content" / "scenes"

MECH_PATTERNS = [
    r"rapport_[abc]", r"cognition", r"intervene", r"truth_level", r"message_modules?",
    r"repair_style", r"final_action", r"invite_retry", r"\battitude\b", r"[+-]\s*\d+\b",
    r"结局[一二三四五1-5]", r"降级[^\n。]{0,6}结局", r"→\s*(?:结局|进入)", r"进入\s*[ABC]\s*线",
    r"clue_[a-z0-9_]+", r"需要线索|缺少线索|线索不足|未取得线索|线索门槛",
    r"add_clues|next_scene|done_when|next_node|checkpoint",
    r"默认推荐(?:组合)?|推荐组合为|默认组合为", r"模块\s*[①②③④⑤⑥⑦⑧⑨⑩]\s*[+＋]",
]
DEV_NOTE_PATTERNS = [
    r"进入正式委托", r"追加追问", r"获得额外信息后", r"可继续选择", r"顺序不影响结果",
    r"不锁后续", r"自由选择[，,]?顺序", r"四条线索检查完毕后", r"检查完毕后解锁",
]


def is_hidden(note: str | None) -> bool:
    if not note:
        return True
    return any(re.search(p, note, re.I) for p in MECH_PATTERNS + DEV_NOTE_PATTERNS)


# (scene_id, choice_short_id, option_id) -> 目标 note 文本
KEEP: dict[tuple[str, str, str], str] = {
    # 序章：探索氛围（原文保留）
    ("scene_00_prologue", "investigate_hub", "listen_clock"): "它给今晚的客人多留了一分钟",
    ("scene_00_prologue", "investigate_hub", "listen_cup"): "茶早就凉了，杯沿却还温着",
    ("scene_00_prologue", "investigate_hub", "listen_lamp"): "灯罩上有雨水晃出的影子",
    # A 线：想象画面（选项内容的一部分；中间一条改写去掉“男人”这种旁白腔）
    ("scene_03_investigation_a", "choice_a1_hub", "lean_xiaoman"): "小满完全遮住，林国平右肩湿透，雨水顺着袖子往下滴。",
    ("scene_03_investigation_a", "choice_a1_hub", "lean_guoping"): "老林遮住了，小满半边身子淋在雨里，打了个喷嚏。",
    ("scene_03_investigation_a", "choice_a1_hub", "lean_middle"): "两人站得有一段距离，伞面不够大，谁都没有被完全遮住，两个人的肩膀各湿一半。",
    # B 线：提问条件（中性操作句）
    ("scene_03_investigation_b", "item_hub", "talk_father"): "看过屋里那几样东西，再问上个月的事",
    # 第四场：还原操作（中性操作句）
    ("scene_04_restore", "choice_4_1", "follow_aqing"): "还原板上会填入阿倾记住的顺序",
    ("scene_04_restore", "choice_4_1", "try_self"): "从空白顺序开始自己排列声音卡",
    ("scene_04_restore", "contradictions_hub", "proceed"): "线索不全也能试；把声音放回原本的顺序",
}


def main() -> None:
    removed = 0
    rewritten = 0
    kept = 0
    for path in sorted(SCENE_DIR.glob("*.json")):
        data = json.loads(path.read_text(encoding="utf-8"))
        scene_id = data["id"]
        changed = False
        for node in data["nodes"]:
            if node.get("type") not in ("choice", "action"):
                continue
            choice_short = node["id"].split(".", 1)[1]
            for opt in node.get("options", []):
                if "note" not in opt:
                    continue
                note = opt["note"]
                if is_hidden(note):
                    continue  # 机制备注，玩家不可见，保留
                key = (scene_id, choice_short, opt["id"])
                if key in KEEP:
                    kept += 1
                    if note != KEEP[key]:
                        opt["note"] = KEEP[key]
                        rewritten += 1
                        changed = True
                else:
                    opt.pop("note")
                    removed += 1
                    changed = True
        if changed:
            text = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
            with path.open("w", encoding="utf-8", newline="\r\n") as handle:
                handle.write(text)
    print(f"removed={removed} rewritten={rewritten} kept_seen={kept}")

    # 复核：剩余玩家可见 note 恰为 10 条且与 KEEP 一致
    visible: list[tuple[str, str, str, str]] = []
    for path in sorted(SCENE_DIR.glob("*.json")):
        data = json.loads(path.read_text(encoding="utf-8"))
        for node in data["nodes"]:
            if node.get("type") not in ("choice", "action"):
                continue
            choice_short = node["id"].split(".", 1)[1]
            for opt in node.get("options", []):
                note = opt.get("note")
                if note and not is_hidden(note):
                    visible.append((data["id"], choice_short, opt["id"], note))
    assert len(visible) == 10, f"可见 note 应为 10 条，实际 {len(visible)}"
    for sid, cid, oid, note in visible:
        assert KEEP.get((sid, cid, oid)) == note, f"意外可见 note：{sid} {cid} {oid} → {note}"
    print("visible notes = 10, all match KEEP")


if __name__ == "__main__":
    main()
