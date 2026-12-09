"""Read the official Parquet split and invoke the pinned GAIA leaderboard scorer."""
import contextlib
import hashlib
import importlib.util
import json
from pathlib import Path
import sys
import urllib.request

REVISION = "9f133d71362e77b3539f1514f31b9c101a545fec"
DIGEST = "0d44c07f3046eec521697c22e3eaca8719cc81e422a8eaf32695c5f22bdac6e2"
SOURCE = f"https://huggingface.co/spaces/gaia-benchmark/leaderboard/resolve/{REVISION}/scorer.py"
SCORER = Path.home() / ".cache" / "simpleagent" / REVISION / "scorer.py"


def verify(content):
    if hashlib.sha256(content).hexdigest() != DIGEST:
        raise ValueError("GAIA scorer checksum mismatch.")


def official_scorer():
    if not SCORER.is_file():
        raise ValueError("Run gaia_bridge.py prepare before evaluating labeled tasks.")
    verify(SCORER.read_bytes())
    spec = importlib.util.spec_from_file_location("gaia_official", SCORER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.question_scorer


def read_rows(path):
    if path.suffix.lower() == ".parquet":
        import pyarrow.parquet as pq
        columns = ["task_id", "Question", "file_name", "Final answer"]
        return pq.read_table(path, columns=columns).to_pylist()
    if path.suffix.lower() != ".jsonl":
        raise ValueError("Choose a GAIA metadata.parquet or metadata.jsonl file.")
    with path.open(encoding="utf-8-sig") as source:
        return [json.loads(line) for line in source if line.strip()]


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stdin.reconfigure(encoding="utf-8-sig")
    action = sys.argv[1]
    if action == "prepare":
        with urllib.request.urlopen(SOURCE, timeout=30) as response:
            content = response.read()
        verify(content)
        SCORER.parent.mkdir(parents=True, exist_ok=True)
        SCORER.write_bytes(content)
        official_scorer()
        print("Official GAIA scorer ready.")
    elif action == "read":
        rows = read_rows(Path(sys.argv[2]))
        tasks = [dict(Id=r["task_id"], Question=r["Question"], File=r.get("file_name"),
                      Expected=r.get("Final answer")) for r in rows]
        if any(t["Expected"] not in (None, "", "?") for t in tasks):
            official_scorer()
        print(json.dumps(tasks))
    elif action == "score":
        score = official_scorer()
        pairs = json.load(sys.stdin)
        with contextlib.redirect_stdout(sys.stderr):
            results = [bool(score(p["Answer"], p["Expected"])) for p in pairs]
        print(json.dumps(results))
    else:
        raise ValueError("Unknown GAIA adapter command.")


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        sys.exit(f"GAIA adapter failed: {error}")
