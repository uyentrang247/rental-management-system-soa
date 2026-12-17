"""Summarize manually graded CSV without treating ungraded answers as failures."""
import csv
import json
import sys
from collections import defaultdict


def summarize(rows):
    grouped = defaultdict(list)
    seen = set()
    fields = ("correctness_0_1", "faithfulness_0_1", "relevance_0_1")
    for row in rows:
        key = (row["configuration"], row["id"])
        if key in seen:
            raise ValueError(f"Duplicate case: {key}")
        seen.add(key)
        for field in fields:
            if row[field].strip() not in ("", "0", "1"):
                raise ValueError(f"Invalid binary score: {key}/{field}")
        grouped[key[0]].append(row)
    return {name: {
        "cases": len(group),
        "fully_graded": sum(all(r[f].strip() for f in fields) for r in group),
        "metrics": {f: {
            "graded": sum(r[f].strip() != "" for r in group),
            "mean": (sum(int(r[f]) for r in group if r[f].strip()) /
                     sum(r[f].strip() != "" for r in group))
                    if any(r[f].strip() for r in group) else None
        } for f in fields}
    } for name, group in grouped.items()}


if __name__ == "__main__":
    with open(sys.argv[1], newline="", encoding="utf-8-sig") as source:
        print(json.dumps(summarize(csv.DictReader(source)), ensure_ascii=False, indent=2))
