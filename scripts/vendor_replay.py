"""离线检查脱敏的含 ID 应答，仅输出候选字段，不打开设备。"""
import argparse
import json
from pathlib import Path

SOURCE = Path(__file__).resolve().parents[1] / "docs/hardware/reference/vendor-replay.json"
CATALOG = json.loads(SOURCE.read_text(encoding="utf-8"))


def replay(model, identity, usage, frame, previous=b""):
    """型号来自采集记录，不从共享接收器推断。未知接口不得作为运行依据。"""
    for rule in CATALOG["replay"]:
        if model != rule["model"] or identity not in rule["ids"] or usage not in rule["usage"]:
            continue
        if len(frame) != rule["size"] or not frame.startswith(bytes.fromhex(rule["prefix"])):
            return None
        if any(frame[int(i)] != v for i, v in rule.get("checks", {}).items()):
            return None
        if "before" in rule and (len(previous) != rule["size"] or
                not previous.startswith(bytes.fromhex(rule["before"])) or previous[rule["online"]] == 0):
            return None
        level = frame[rule["level"]]
        if not 1 <= level <= 100:
            return None
        state = "unknown"
        if "charge" in rule:
            state = rule["states"].get(str(frame[rule["charge"]]), state)
        return {"candidatePercent": level, "candidateState": state, "evidence": rule["source"]}
    return None


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("model", choices=[r["model"] for r in CATALOG["replay"]])
    parser.add_argument("identity", help="VID:PID")
    parser.add_argument("usage", help="PAGE:USAGE，未知 usage 的资料按目录写 *")
    parser.add_argument("reply", type=bytes.fromhex)
    parser.add_argument("--previous", type=bytes.fromhex, default=b"")
    args = parser.parse_args()
    print(json.dumps(replay(args.model, args.identity, args.usage, args.reply, args.previous)))
