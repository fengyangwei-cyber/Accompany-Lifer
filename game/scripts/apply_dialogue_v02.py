"""一次性迁移脚本：第一案台词去 AI 味改写 v0.2。

- 精确匹配旧文本后替换，避免静默改错行；
- 在 scene_01 / scene_04 各插入 2 个拆轮节点并重连 next；
- 保持 2 空格缩进、ensure_ascii=False、CRLF 行尾与末尾换行。
"""

from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCENE_DIR = ROOT / "content" / "scenes"

# scene_file -> {short_id: (old_text, new_text)}
EDITS: dict[str, dict[str, tuple[str, str]]] = {
    "scene_01_arrival": {
        "line_aqing_02": ("这儿。请把我修直。不是能撑开就行，是一点也别歪。", "这儿。……得修直。歪一点都不行。"),
        "line_aqing_straight": (
            "歪伞会把雨漏给不该淋的人。修直了，老林撑着我走出去，小满就不会看见我坏了。",
            "会漏。歪哪边，雨就往哪边淌。上个月我一断，老林半边身子都湿透了……小满全看见了。",
        ),
        "line_steward_repair_rain": ("修直以后，您希望他们怎么做？", "修直了，然后呢？"),
        "line_aqing_both": (
            "我希望他们像从前一样，一起站回我下面。您能连同上个月那场雨，也一起修掉吗？",
            "然后……老林还撑我出门，小满回来，还肯往我底下站。跟从前一样。",
        ),
        "line_steward_proof": (
            "您似乎很确定，只要她看见您，就一定还愿意站回来。",
            "你就这么有把握？她回来，还肯往你底下站？",
        ),
        "line_aqing_insist": ("她若还肯站进我下面，就说明我没有把雨漏错。", "她只要还肯站进来，就是没怪我。"),
    },
    "scene_02_inspection": {
        "clue_04_line_steward_push": ("伞里不会有“只是垃圾”的东西。先留着。", "垃圾不垃圾的，先留着。"),
        "sound_line_steward_challenge": (
            "也可能，她生气和害怕不是一回事。您听见这一段时，确定没有别的意思吗？",
            "她生气，也可能是吓着了。你就没想过，还有别的意思？",
        ),
    },
    "scene_03_investigation_a": {
        "line_aqing_a3_02": (
            "原来他不是在留我。他是在练，怎么把我撑到她那边。",
            "……他不是在留我。他是在练。练怎么把我撑到她那边。",
        ),
        "line_steward_a4": (
            "您刚说，他是在练怎么把伞撑稳。可要把伞撑稳，好像不只需要把您修直。",
            "你刚说，他是在练怎么把伞撑稳。……可光把你修直，好像不够。",
        ),
    },
    "scene_03_investigation_b": {
        "line_steward_credential": (
            "林师傅您好，我是万物告白事务所的修伞师傅。昨晚有客人把一把藏青旧伞送到店里，柄套里夹着这张写着您住址的旧纸条。我想先确认，这把伞是不是您的。",
            "我是前头街上修伞的。昨晚有人把这伞放我店门口了，柄里头塞着张纸条，写着这地址。您瞧瞧，是不是您的？",
        ),
        "line_steward_01": (
            "店门口没见到送伞的人。您先看看是不是您的；修这处断骨，我也得问清楚它是什么时候摔的。",
            "放门口就走了，没见着人。……这道口子新，摔得不轻吧？什么时候的事？",
        ),
        "item3_line_guoping": (
            "小毛病，老伤了。她非大惊小怪，挂号、缴费，都是她在手机上弄的，拦都拦不住。",
            "小毛病，老伤了。她非说我小题大做，挂号、缴费，都是她在手机上弄的，拦都拦不住。",
        ),
        "b3_line_steward_01": (
            "我只是来修伞的，本不该多问。可这把伞修了七次，断口又和南站有关。那天到底怎么摔的，您愿意说说吗？",
            "这伞我数了，缝过七回。一道压一道。……新断的这道，是在南站摔的吧？",
        ),
        "b3_line_aqing": (
            "老林只是听错了吧。要是连他都这么想，那我说的话也不算错。",
            "你看，连他都这么想。……那就不怪我一个吧？",
        ),
        "b3_line_steward_confront": (
            "你在替他难过，还是在庆幸终于有人比你更错？",
            "他这么一说……你倒好像松了口气。",
        ),
    },
    "scene_03_investigation_c": {
        "line_steward_01": (
            "林小姐您好，我是万物告白事务所的修伞师傅。有位顾客把令尊常用的旧伞送来修，登记时留了您这个号码。伞骨断口需要确认，方便占用您几分钟吗？",
            "喂，林小姐吗？我这儿是万物告白事务所，修伞的。您爸那把藏青旧伞在我店里，单子上留的您这个电话。想跟您核对一下断口——就两分钟，行吗？",
        ),
        "line_steward_reassure": (
            "人没事。修的是上个月留下的断口，他这会儿不在我这儿。我只想确认这件东西该怎么修。",
            "人没事。伞是上个月摔断的，他不在我这儿。我就是想弄明白该怎么修，免得修坏了。",
        ),
        "line_steward_02": (
            "行，伞可以先留在店里。您要是知道断口是怎么来的，也请告诉我，免得我修错。",
            "行，伞先放我这儿。您要是记得这口子是怎么来的，跟我说一声。",
        ),
        "c4_line_steward": (
            "如果方便问，他平时只用这把旧伞吗？我想知道该怎么修，才不给他添麻烦。",
            "他平时只用这把旧伞？……我想知道该怎么修，才不给他添麻烦。",
        ),
        "c5_line_steward": (
            "嗯。箱子停下以后，她是跑着去的。你听见的是行李箱，却把后面最重要的声音漏了。",
            "嗯。箱子停了，她跑回去了。……你听见的是箱子。后面的，你没听见。",
        ),
        "c5_line_aqing_03": (
            "是我记错了吗？还是……我只记住了我想记住的部分？",
            "……是我记错了？还是我就光记住了那一段？",
        ),
    },
    "scene_04_restore": {
        "contradiction_2_line_steward": (
            "上个月，南站便利店，摔倒后第六分钟，有人买了毛巾。包装纸夹在你的伞里。",
            "上个月，南站便利店。你摔了以后第六分钟，有人买了条毛巾。包装纸就卡在你伞里。",
        ),
        "truth_line_aqing_refuse_rehear": (
            "别放了。如果后面不是她离开，那我这些年到底在替谁认错？",
            "别放了。",
        ),
        "truth_line_steward_push_rehear": (
            "我也不知道。可这次不能停在你最熟悉的那一句。",
            "我也不知道。……可这回，咱们把后面听完。",
        ),
        "truth_line_aqing_collapse_01": (
            "原来不是伞先断才让她走。是我先没听见她回来。",
            "她回来了……我光听见箱子。……是我没听见。",
        ),
        "truth_line_aqing_collapse_02": (
            "那我该怎么办。只要我仍然是坏了的那一个，我至少还知道该怎么修。",
            "那我怎么办。……我老觉得，只要还坏着，就总有东西等着我修。",
        ),
        "truth_line_aqing_collapse_03": (
            "既然错不在我，我被修好以后，还会剩下什么？",
            "错不在我……那修好了，还有我什么事？",
        ),
        "truth_line_aqing_collapse_04": (
            "那就把我修成全新的。修得像那场雨从来没落下。",
            "那就……修吧。修新一点，旧的都磨掉，别留印子。",
        ),
        "truth_line_steward_after_collapse": (
            "我会修好你的伞骨。那场雨不会被修掉。",
            "伞骨我给你接上。……可上个月那事，抹不掉。",
        ),
    },
    "scene_05_recommit": {
        "wish": (
            "修好伞骨，只是让你能再撑开。等你牵挂的事有了着落，你才可能变回一把普通的伞。",
            "修好伞骨，你就能重新撑开了。……等你牵挂的那件事落了地，你才会变回一把普通的伞。",
        ),
        "let_go": (
            "所以别问我怕不怕失去。先把我修好，送我去。",
            "别问了。先把我修好，送我去。",
        ),
        "line_steward_boundary": (
            "你要我送去的是伞。你要他们重演的，才是你的心结。",
            "你让我送的哪是伞。你是要他们照老样子，再走一遍。",
        ),
        "line_steward_last_question": (
            "所以你宁愿自己一直坏着，也不敢让他们自己把话说完？",
            "……所以你就宁可一直坏着。坏着，才还有你的事，是吧。",
        ),
    },
    "scene_06_intervention": {
        "line_aqing_01": (
            "十一点半了。现在就去南站。只要老林还愿意站在那里，就说明这个家没有散。",
            "十一点半了。现在就去南站。老林还肯站到那儿，这个家就没散。",
        ),
        "b_line_steward_01": (
            "林师傅，我是修伞师傅。伞还没交给您，有件事我得当面说。您现在去南站，小满知道以后只会更担心。先坐下，咱们商量怎么告诉她，行吗？",
            "林师傅，我是修伞的。伞还没给您呢。……您现在还要去南站？小满知道了，又该着急了。",
        ),
        "b_line_steward_02": (
            "可您要是再倒在站口，她下车看见的就不是父亲来接她，而是又一个要送去医院的病人。",
            "您听我说完这一句。您今天要是再倒在站口，她下车看见的，可就不是接她的爸了。",
        ),
        "c_line_steward_01": (
            "林师傅，我不是来替小满劝您的。伞修好了，里面还留着一些您和她都没听完的声音。您愿意跟我去店里，亲自听一遍吗？",
            "林师傅，我不是来替小满劝您的。伞修好了，里面还留着些声音，您和她都没听完。您愿意跟我回店里，自己听一遍吗？",
        ),
        "c_line_aqing_resist": (
            "等一下。别叫她来。他们会在我面前把话说清，然后谁也不再需要我解释。",
            "等一下。别叫她来。……他们要是当面把话说清了，还要我干什么。",
        ),
        "c_line_steward_boundary": (
            "你本来就是一把伞。让他们听见，不等于替他们下命令。",
            "你让他们听见就行。听完怎么想，是他们的事。",
        ),
        "c_epilogue_partial_line_aqing": (
            "他们还是没来。是不是我把话说得太晚，也已经没有用了？",
            "他们还是没来。……是不是太晚了。我说什么，都没用了。",
        ),
        "c_epilogue_partial_line_steward": (
            "不是每一把伞，都能把两个人推到同一处避雨。",
            "伞能挡雨。……别的，得他们自己来。",
        ),
        "c_epilogue_line_aqing_01": (
            "让我来。他们只要有我在，就会知道该听谁解释。",
            "让我来。他们一见面，又得吵起来。",
        ),
        "c_epilogue_line_steward_01": (
            "不。这一次，让他们自己说。",
            "不。让他们自己说。",
        ),
        "c_epilogue_line_guoping_02": (
            "那天，我只听见“别来”。我以为是你不愿意让这些人看见我。",
            "那天……我就听见一句“别来”。我还当你是嫌我，让站口那么多人看着。",
        ),
        "c_epilogue_line_xiaoman_02": (
            "我怕你起不来。爸，我怕我回来晚一步，就再也叫不醒你。",
            "我怕你起不来。爸……我怕我晚回来一步，叫都叫不醒你。",
        ),
        "c_epilogue_line_xiaoman_05": (
            "是真问我。我说不想，就是不想；我说想，你再来。还有，你得像个普通人一样等我，不是拿膝盖等。",
            "这回你得真问。我说不用，你就真别来。……真要来，把腿养好了再来。别拿膝盖等。",
        ),
        "c_epilogue_line_aqing_03": (
            "原来不用把我修直。他们站近一点，我就不用一直歪着了。",
            "他们往中间站一点……我就不用歪了。",
        ),
        "d_line_steward": (
            "委托写的是修好。我修好了。他们要不要见面、要不要开口，我替谁拿主意都不合适。",
            "委托上写的是修伞，我修好了。见不见面、开不开口，那是他们自己的事，我替不了。",
        ),
    },
}

# (scene_file, old_substring, new_substring) 整段替换（用于长句中的局部，或旁白内引语）
SUBSTR_EDITS: list[tuple[str, str, str]] = [
    (
        "scene_03_investigation",
        "阿倾嘴上在选调查方向，视线却一直落在那把旧伞上。它忽然压低声音：“查这些做什么？先把我修好。只要赶得及送去，他们就不会再吵。”",
        "阿倾嘴上在选调查方向，视线却一直落在那把旧伞上。它忽然压低声音：“查这些做什么？先把我修好。……修好了送回去，就都好了。”",
    ),
    (
        "scene_03_investigation_c",
        "医生当面跟他说少走路、少站立。",
        "医生当面说的，让他少走、少站。",
    ),
]

# scene_file -> {choice_short_id: {option_id: (old_text, new_text)}}
CHOICE_EDITS: dict[str, dict[str, dict[str, tuple[str, str]]]] = {
    "scene_02_inspection": {
        "choice_2_2": {
            "agree": ("“好，先按你的版本记下。”", "“好，先照你说的记下。”"),
            "neutral": ("“声音还没结束，现在下结论太早。”", "“还没听完呢，急什么。”"),
        }
    },
    "scene_03_investigation_a": {
        "choice_a3_response": {
            "she_is_28": ("“别又把‘更用力修好自己’当成答案。”", "“这回修直了，下回呢？”"),
            "maybe": ("“先记住刚才那一幕，别急着下结论。”", "“先记住刚才那一幕。”"),
            "you_are_right": ("“先把伞修稳，其他事等他们自己决定。”", "“先把伞修稳。别的，等他们自己说。”"),
        }
    },
    "scene_03_investigation_b": {
        "choice_b2": {
            "gentle_probe": (
                "“您不是怕丢人。您怕从今以后，她不再需要您一直在雨里等着。”",
                "“您怕的不是站口那点脸面。您怕的是她往后……什么事都不找您了。”",
            ),
            "direct_hit": (
                "“她说‘别来’，是在阻止您继续拿膝盖证明自己还有用。”",
                "“她说‘别来’，是怕您这回真起不来。”",
            ),
        }
    },
}

# scene_file -> [(anchor_short_id, [node_dict, ...])]，节点插在 anchor 之后并重连 next
INSERTIONS: dict[str, list[tuple[str, list[dict]]]] = {
    "scene_01_arrival": [
        (
            "line_aqing_both",
            [
                {
                    "id": "scene_01_arrival.line_steward_last_month",
                    "type": "dialogue",
                    "speaker": "主理人",
                    "text": "那上个月的事呢？",
                    "next": "scene_01_arrival.line_aqing_last_month",
                },
                {
                    "id": "scene_01_arrival.line_aqing_last_month",
                    "type": "dialogue",
                    "speaker": "阿倾",
                    "emotion": "动摇",
                    "text": "……能不能，就当没下过那场雨？",
                    "next": "scene_01_arrival.line_aqing_03",
                },
            ],
        )
    ],
    "scene_04_restore": [
        (
            "truth_line_aqing_refuse_rehear",
            [
                {
                    "id": "scene_04_restore.truth_line_steward_why",
                    "type": "dialogue",
                    "speaker": "主理人",
                    "text": "为什么？",
                    "next": "scene_04_restore.truth_line_aqing_refuse_reason",
                },
                {
                    "id": "scene_04_restore.truth_line_aqing_refuse_reason",
                    "type": "dialogue",
                    "speaker": "阿倾",
                    "emotion": "动摇",
                    "direction": "声音发紧，别过脸",
                    "text": "……要是她压根没走呢？那我这十五年，不是白怪自己了？",
                    "next": "scene_04_restore.truth_line_steward_push_rehear",
                },
            ],
        )
    ],
}


def load(scene: str) -> dict:
    path = SCENE_DIR / f"{scene}.json"
    return json.loads(path.read_text(encoding="utf-8"))


def save(scene: str, data: dict) -> None:
    path = SCENE_DIR / f"{scene}.json"
    text = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
    with path.open("w", encoding="utf-8", newline="\r\n") as handle:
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
    for short, opts in CHOICE_EDITS.get(scene, {}).items():
        node = nodes.get(short)
        if node is None or node.get("type") not in ("choice", "action"):
            raise KeyError(f"{scene}.{short} 不存在或不是 choice")
        by_opt = {o["id"]: o for o in node["options"]}
        for opt_id, (old_t, new_t) in opts.items():
            opt = by_opt.get(opt_id)
            if opt is None:
                raise KeyError(f"{scene}.{short}:{opt_id} 不存在")
            if opt.get("text") == new_t:
                continue
            if opt.get("text") != old_t:
                raise ValueError(f"{scene}.{short}:{opt_id} 旧文本不匹配：{opt.get('text')!r}")
            opt["text"] = new_t
            count += 1
    for s, old, new in SUBSTR_EDITS:
        if s != scene:
            continue
        hits = 0
        for node in data["nodes"]:
            text = node.get("text")
            if isinstance(text, str) and old in text:
                node["text"] = text.replace(old, new)
                hits += 1
                count += 1
            elif isinstance(text, str) and new in text:
                hits += 1  # 已应用
        if hits != 1:
            raise ValueError(f"{scene} 子串替换命中 {hits} 次：{old!r}")
    return count


def apply_insertions(scene: str, data: dict) -> int:
    nodes = data["nodes"]
    index = {n["id"]: i for i, n in enumerate(nodes)}
    added = 0
    for anchor_short, chain in INSERTIONS.get(scene, []):
        anchor_id = f"{scene}.{anchor_short}"
        if chain[0]["id"] in index:
            continue  # 已应用
        anchor = nodes[index[anchor_id]]
        tail_next = anchor.get("next")
        if not tail_next:
            raise ValueError(f"{anchor_id} 没有 next，无法插入")
        anchor["next"] = chain[0]["id"]
        for i, node in enumerate(chain):
            node["next"] = chain[i + 1]["id"] if i + 1 < len(chain) else tail_next
        pos = index[anchor_id] + 1
        for offset, node in enumerate(chain):
            if node["id"] in index:
                raise ValueError(f"重复节点 id：{node['id']}")
            nodes.insert(pos + offset, node)
            added += 1
    return added


def main() -> None:
    total_text = 0
    total_added = 0
    scenes = sorted(set(EDITS) | set(CHOICE_EDITS) | set(INSERTIONS) | {s for s, _, _ in SUBSTR_EDITS})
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
    print(f"TOTAL text={total_text} added={total_added}")


if __name__ == "__main__":
    main()
