#!/usr/bin/env python3
"""Writes the results of a run into TEST_REPORT.md, so that no result is copied by hand.

Usage: tools/test-report.py <evidence x64> <evidence arm64> <core tests> <windows tests> <E2E run id> <CI run id>
"""
import pathlib, re, sys

folders, (core, win, e2e_run, ci_run) = [pathlib.Path(p) for p in sys.argv[1:3]], sys.argv[3:7]
report = pathlib.Path(__file__).parent.parent / "TEST_REPORT.md"
commits = {(f / "commit.txt").read_text(encoding="utf-8-sig").strip() for f in folders}
assert len(commits) == 1, f"evidence of different commits: {commits}"

def results(folder):
    rows = re.findall(r"^\| (?!Scenario|---)(.+?) \| (pass|\*\*FAIL\*\*) \| ([\d.]+) \|", (folder / "results.md").read_text(encoding="utf-8"), re.M)
    return {name: (result, seconds) for name, result, seconds in rows}

x64, arm = map(results, folders)
names = list(dict.fromkeys([*x64, *arm]))
cell = lambda r: f"{r[0]} ({r[1]} s)" if r else "not run"
table = "\n".join(["| Scenario | x64 | ARM64 |", "|---|---|---|", *(f"| {n} | {cell(x64.get(n))} | {cell(arm.get(n))} |" for n in names)])
url = "https://github.com/Rsign1279/Windows-Dynamic-Island"
commit = commits.pop()
runs = (f"Results are for commit [`{commit[:7]}`]({url}/commit/{commit}): [end-to-end run]({url}/actions/runs/{e2e_run}), "
        f"[build, tests and installer]({url}/actions/runs/{ci_run}).")

text = report.read_text(encoding="utf-8")
def fill(name, value):
    global text
    text, n = re.subn(rf"<!--{name}-->.*?<!--/{name}-->", lambda _: f"<!--{name}-->{value}<!--/{name}-->", text, flags=re.S)
    assert n == 1, name
for name, value in {"core": core, "win": win, "e2e": str(len(names)), "runs": runs, "table": f"\n{table}\n"}.items(): fill(name, value)
report.write_text(text, encoding="utf-8")
failed = [n for n in names if any("FAIL" in (r.get(n) or [""])[0] for r in (x64, arm))]
print(f"{len(names)} scenarios, failed: {failed or 'none'}")
