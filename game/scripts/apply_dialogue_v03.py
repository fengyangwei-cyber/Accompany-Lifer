"""一次性迁移脚本：第一案台词 v0.3（结构拆轮 + 称谓/口径/跨文件一致性）。

- 精确匹配旧文本后替换，幂等可重跑；
- 插入拆轮节点并重连 next；
- 结局页引语对齐场景新词；
- 保持 2 空格缩进、ensure_ascii=False、原有行尾与末尾换行。
"""

from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCENE_DIR = ROOT / "content" / "scenes"

EDITS: dict[str, dict[str, tuple[str, str]]] = {
    "scene_01_arrival": {
        "inquiry_02": (
            "十五年，也许更久。我是老林用第一笔退休金买的。小满小学第一天，就是我接的。",
            "十五年，也许更久。我是老林用攒了半年的钱买的。小满小学第一天，就是我接的。",
        ),
    },
    "scene_03_investigation": {
        "line_steward_refuse": (
            "我可以修你。但我不会替你，把它没听见的话补成结论。",
            "我可以修你。可你没听见的那些，我不能替你编。",
        ),
    },
    # S03C：称谓统一（第二场起阿倾对主理人用“你”）、小满口述拆轮
    "scene_03_investigation_c": {
        "c2_line_xiaoman_01": (
            "上个月，他为了接我，在南站门口摔了一跤，膝盖旧伤全扯了，伞都摔断了。医生当面说的，让他少走、少站。结果呢？他转头就跟我说“没事”，这礼拜又开始查时刻表，说周日还要来。",
            "上个月，他为了接我，在南站门口摔了一跤。膝盖旧伤全扯了，伞都摔断了。",
        ),
        "c3_line_xiaoman_04": (
            "后来我把他扶到边上，他站不直。我让他别动，我跑去找站务，又跑到便利店给他买毛巾、买热水。我拖着箱子不方便，就先把箱子推到他旁边……我来来回回跑了好几分钟。等我拿着毛巾回来，他抱着那把破伞，坐在那儿，像个做错事的小孩。",
            "后来我把他扶到边上，他站不直。我让他别动，跑去找站务，又跑到便利店买毛巾、买热水。",
        ),
    },
    "scene_04_restore": {
        "line_aqing_01": (
            "您不信我？我那天就躺在那儿啊。",
            "你不信我？我那天就躺在那儿啊。",
        ),
        "contradiction_3_line_staff": (
            "上个月那场雨啊？记得记得。一个老先生在 3 号口滑倒，他姑娘本来拖着箱子出来的，又跑回来，急得不行，来我们岗亭喊人，还去隔壁买了毛巾。我们帮着扶到边上的。老先生不肯去医院，姑娘气得直哭。",
            "上个月那场雨啊？记得记得。一个老先生在 3 号口滑倒，他姑娘本来拖着箱子出来的，又跑回来，急得不行，来我们岗亭喊人。",
        ),
        "truth_line_aqing_refuse_reason": (
            "……要是她压根没走呢？那我这十五年，不是白怪自己了？",
            "……要是她压根没走呢？那我这些天，不是白怪自己了？",
        ),
        "partial_line_steward": (
            "今天我们只能走到这里。剩下的，也许要等下一次再问。",
            "今天先到这儿。……剩下的，下回再问吧。",
        ),
    },
    "scene_05_recommit": {
        "return": ("以后下雨，我还能来这儿找您吗？", "以后下雨，我还能来这儿找你吗？"),
        "ordinary": (
            "我还能替他们挡雨。只要您把伞骨修直，我就还和前十五年一样有用。",
            "我还能替他们挡雨。只要你把伞骨修直，我就还和前十五年一样有用。",
        ),
        "line_aqing_01": (
            "您说，她那天喊“别来”的时候，是不是吓坏了？",
            "你说，她那天喊“别来”的时候，是不是吓坏了？",
        ),
    },
    "scene_06_intervention": {
        "c_reply_high": (
            "地址发我。我也想听听，他那把破伞到底记了什么。",
            "地址发我。……这回我不光想听，我还要当面问问他。",
        ),
        "c_retry_success": (
            "……地址发我。我把行李放一下就来。复查单和病历我都带着。",
            "……行，我说不过您。地址发我。我放下行李就过去。",
        ),
    },
}

# scene -> [(anchor_short_id, [node, ...])]；节点插在 anchor 之后并重连 next
INSERTIONS: dict[str, list[tuple[str, list[dict]]]] = {
    "scene_02_inspection": [
        (
            "line_aqing_confession",
            [
                {
                    "id": "scene_02_inspection.line_steward_reach",
                    "type": "dialogue",
                    "speaker": "主理人",
                    "text": "……走不回去就别硬走。今晚还睡伞架那儿。",
                    "next": "scene_02_inspection.stage_aqing_smile",
                }
            ],
        )
    ],
    "scene_03_investigation_c": [
        (
            "c2_line_xiaoman_01",
            [
                {
                    "id": "scene_03_investigation_c.c2_line_steward_02",
                    "type": "dialogue",
                    "speaker": "主理人",
                    "text": "医生怎么说？",
                    "next": "scene_03_investigation_c.c2_line_xiaoman_01b",
                },
                {
                    "id": "scene_03_investigation_c.c2_line_xiaoman_01b",
                    "type": "dialogue",
                    "speaker": "林小满",
                    "text": "医生当面说的，让他少走、少站。结果呢？他转头就跟我说“没事”，这礼拜又开始查时刻表，说周日还要来。",
                    "next": "scene_03_investigation_c.c2_stage_emphasis",
                },
            ],
        ),
        (
            "c3_line_xiaoman_04",
            [
                {
                    "id": "scene_03_investigation_c.c3_line_steward_04",
                    "type": "dialogue",
                    "speaker": "主理人",
                    "text": "箱子呢？",
                    "next": "scene_03_investigation_c.c3_line_xiaoman_04b",
                },
                {
                    "id": "scene_03_investigation_c.c3_line_xiaoman_04b",
                    "type": "dialogue",
                    "speaker": "林小满",
                    "text": "推到他旁边了呀。……等我拿着毛巾回来，他抱着那把破伞，坐在那儿，像个做错事的小孩。",
                    "next": "scene_03_investigation_c.clue_c2",
                },
            ],
        ),
    ],
    "scene_04_restore": [
        (
            "contradiction_3_line_staff",
            [
                {
                    "id": "scene_04_restore.contradiction_3_line_steward_ask",
                    "type": "dialogue",
                    "speaker": "主理人",
                    "text": "后来呢？",
                    "next": "scene_04_restore.contradiction_3_line_staff_02",
                },
                {
                    "id": "scene_04_restore.contradiction_3_line_staff_02",
                    "type": "dialogue",
                    "speaker": "站务员",
                    "text": "还去隔壁便利店买了毛巾。我们帮着扶到边上的。老先生不肯去医院，姑娘气得直哭。",
                    "next": "scene_04_restore.contradiction_3_line_steward",
                },
            ],
        )
    ],
}

# 结局页引语对齐场景新词（原文精确子串替换，保留原格式与行尾）
ENDING_EDITS: list[tuple[str, str, str]] = [
    (
        "content/endings/ending_04.json",
        "阿倾站在窗前，望着越下越密的雨：“你真的……不送去吗？”",
        "阿倾站在窗前，望着越下越密的雨：“你真的……不送我去吗？只要我站到他们中间，就还能像从前一样。”",
    ),
    (
        "content/endings/ending_04.json",
        "主理人：“委托写的是‘修好’。我修好了。”",
        "主理人：“委托上写的是修伞，我修好了。见不见面、开不开口，那是他们自己的事，我替不了。”",
    ),
    (
        "content/endings/ending_01.json",
        "你看，我就说吧。她看到我，会笑的。这次……接到了。",
        "你看，她看到我，还是会笑的。这次……接到了。",
    ),
]


def load(scene: str) -> dict:
    return json.loads((SCENE_DIR / f"{scene}.json").read_text(encoding="utf-8"))


def save(scene: str, data: dict) -> None:
    text = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
    with (SCENE_DIR / f"{scene}.json").open("w", encoding="utf-8", newline="\r\n") as handle:
        handle.write(text)


def apply_text_edits(scene: str, data: dict) -> int:
    nodes = {n["id"].split(".", 1)[1]: n for n in data["nodes"]}
    count = 0
    for short, (old, new) in EDITS.get(scene, {}).items():
        node = nodes.get(short)
        if node is None or node.get("type") != "dialogue":
            raise KeyError(f"{scene}.{short} 不存在或不是 dialogue")
        if node["text"] == new:
            continue
        if node["text"] != old:
            raise ValueError(f"{scene}.{short} 旧文本不匹配：{node['text']!r}")
        node["text"] = new
        count += 1
    return count


def apply_insertions(scene: str, data: dict) -> int:
    nodes = data["nodes"]
    added = 0
    for anchor_short, chain in INSERTIONS.get(scene, []):
        index = {n["id"]: i for i, n in enumerate(nodes)}  # 每次插入后重建，避免下标失效
        if chain[0]["id"] in index:
            continue  # 已应用
        anchor_id = f"{scene}.{anchor_short}"
        anchor = nodes[index[anchor_id]]
        tail_next = anchor.get("next")
        if not tail_next:
            raise ValueError(f"{anchor_id} 没有 next，无法插入")
        anchor["next"] = chain[0]["id"]
        for i, node in enumerate(chain):
            node["next"] = chain[i + 1]["id"] if i + 1 < len(chain) else tail_next
        pos = index[anchor_id] + 1
        for offset, node in enumerate(chain):
            nodes.insert(pos + offset, node)
            added += 1
    return added


def apply_ending_edits() -> int:
    count = 0
    for rel, old, new in ENDING_EDITS:
        path = ROOT / rel
        raw = path.read_bytes().decode("utf-8")
        if new in raw:
            continue
        if old not in raw:
            raise ValueError(f"{rel} 未找到待替换文本：{old[:24]!r}")
        path.write_bytes(raw.replace(old, new, 1).encode("utf-8"))
        count += 1
    return count


def main() -> None:
    scenes = sorted(set(EDITS) | set(INSERTIONS))
    total_text = 0
    total_added = 0
    for scene in scenes:
        data = load(scene)
        before = len(data["nodes"])
        n_text = apply_text_edits(scene, data)
        n_add = apply_insertions(scene, data)
        if n_text or n_add:
            save(scene, data)
        total_text += n_text
        total_added += n_add
        print(f"{scene}: text={n_text} added={n_add} nodes {before}->{len(data['nodes'])}")
    n_end = apply_ending_edits()
    print(f"TOTAL text={total_text} added={total_added} endings={n_end}")


if __name__ == "__main__":
    main()
