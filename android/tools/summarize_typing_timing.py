"""Summarize numeric timing records. No input text or application data is accepted."""
import argparse
import json
from pathlib import Path


def distribution(values):
    values = sorted(values)
    if not values:
        return {"count": 0}

    def percentile(p):
        position = (len(values) - 1) * p
        low = int(position)
        high = min(low + 1, len(values) - 1)
        return round(values[low] + (values[high] - values[low]) * (position - low), 2)

    return {"count": len(values), "min_ms": values[0], "p50_ms": percentile(.5),
            "p90_ms": percentile(.9), "p95_ms": percentile(.95), "max_ms": values[-1]}


def summarize(events):
    allowed = {"version", "run", "sequence", "elapsedMs", "kind", "intervalMs", "delayMs", "idleMs", "durationMs", "status", "callId", "phase"}
    for row in events:
        if not set(row) <= allowed or any(value is not None and type(value) is not int for value in row.values()):
            raise ValueError("Unexpected non-numeric timing payload")
        if row.get("version") != 1 or row.get("kind") not in range(1, 10) or row.get("elapsedMs", -1) < 0:
            raise ValueError("Unsupported timing event")
    rows = sorted(events, key=lambda row: (row.get("run", 0), row["elapsedMs"], row.get("sequence", 0)))
    pauses = evaluated = on_time = displayed = censored = 0
    for index, row in enumerate(rows):
        if row["kind"] != 2:
            continue
        pauses += 1
        following = []
        action = None
        for next_row in rows[index + 1:]:
            if next_row.get("run") != row.get("run"):
                break
            if next_row["kind"] in (1, 6, 7, 8):
                action = next_row
                break
            following.append(next_row)
        if action is None:
            censored += 1
            continue
        starts = [item for item in following if item["kind"] == 3]
        if not starts:
            continue
        evaluated += 1
        if any(item["kind"] == 9 for item in following):
            displayed += 1
        ends = {item.get("callId"): item for item in following if item["kind"] == 4}
        if all(item.get("callId") in ends and ends[item["callId"]].get("status") == 1 for item in starts):
            on_time += 1
    return {
        "events": len(rows),
        "input_intervals": distribution([r["intervalMs"] for r in rows if r["kind"] == 1 and r.get("intervalMs") is not None]),
        "selected_wait": distribution([r["delayMs"] for r in rows if r["kind"] == 1 and r.get("delayMs") is not None]),
        "idle_before_confirm_or_selection": distribution([r["idleMs"] for r in rows if r["kind"] in (6, 7) and r.get("idleMs") is not None]),
        "idle_at_review_trigger": distribution([r["idleMs"] for r in rows if r["kind"] == 2 and r.get("idleMs") is not None]),
        "review_call_duration": distribution([r["durationMs"] for r in rows if r["kind"] == 4 and r.get("durationMs") is not None]),
        "review_calls_cancelled": sum(r["kind"] == 4 and r.get("status") == 2 for r in rows),
        "pause_triggers": pauses,
        "pauses_without_next_observed_action": censored,
        "review_cycles_with_next_action": evaluated,
        "review_cycles_successful_before_next_action": on_time,
        "review_cycles_displayed_before_next_action": displayed,
        "successful_before_next_action_fraction": round(on_time / evaluated, 4) if evaluated else None,
        "displayed_before_next_action_fraction": round(displayed / evaluated, 4) if evaluated else None,
    }


def self_test():
    rows = [dict(version=1, run=1, sequence=i, elapsedMs=t, kind=k, **extra)
            for i, (t, k, extra) in enumerate([
                (0, 1, {}), (100, 1, {"intervalMs": 100, "delayMs": 350}),
                (450, 2, {"idleMs": 350, "delayMs": 350}),
                (450, 3, {"callId": 1}), (500, 4, {"callId": 1, "durationMs": 50, "status": 1}), (510, 9, {"status": 1}),
                (600, 6, {"idleMs": 500})])]
    result = summarize(rows)
    assert result["input_intervals"]["p50_ms"] == 100
    assert result["successful_before_next_action_fraction"] == 1
    assert result["displayed_before_next_action_fraction"] == 1
    assert summarize(rows[:-1])["pauses_without_next_observed_action"] == 1
    try:
        summarize([dict(version=1, kind=1, elapsedMs=0, text="forbidden")])
    except ValueError:
        pass
    else:
        raise AssertionError("Text payload was accepted")
    print("PASS: timing quantiles, completed/censored pause cycles and non-numeric rejection")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("events", nargs="?", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        self_test()
    else:
        if args.events is None:
            parser.error("events.jsonl is required")
        events = [json.loads(line) for line in args.events.read_text(encoding="utf-8").splitlines() if line.strip()]
        result = json.dumps(summarize(events), ensure_ascii=False, indent=2)
        if args.output:
            args.output.write_text(result, encoding="utf-8")
        print(result)
