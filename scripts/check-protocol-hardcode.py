#!/usr/bin/env python3
"""拒绝在品牌插件代码里新增协议数字常量。

只检查本次改动/新增的 .cs；Plugins/Protocol/ 与测试不在范围内。
例外必须写成 `// protocol-data-exception: 理由`，并在审查中说明。
"""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PLUGIN_ROOT = ROOT / "src" / "VigilWatt.Core" / "Plugins"
PROTOCOL_DIR = PLUGIN_ROOT / "Protocol"
HEX = re.compile(r"(?<![A-Za-z0-9_])0x[0-9A-Fa-f]{2,}")


def code_only(line: str) -> str:
    """去掉注释与字符串字面量；日志文案里的 0x4D 不是协议常量。"""
    line = line.split("//", 1)[0]
    output: list[str] = []
    quote = ""
    escaped = False
    for char in line:
        if quote:
            if escaped:
                escaped = False
            elif char == "\\":
                escaped = True
            elif char == quote:
                quote = ""
            continue
        if char in {'"', "'"}:
            quote = char
            continue
        output.append(char)
    return "".join(output)


def git_lines(*args: str) -> list[str]:
    result = subprocess.run(
        ["git", *args], cwd=ROOT, capture_output=True, text=True,
        encoding="utf-8", errors="replace", check=True
    )
    return [line for line in result.stdout.splitlines() if line.strip()]


def changed_files() -> list[Path]:
    tracked = git_lines("diff", "--name-only", "--diff-filter=ACMR")
    untracked = git_lines("ls-files", "--others", "--exclude-standard")
    return sorted({
        (ROOT / name).resolve()
        for name in tracked + untracked
        if name.endswith(".cs")
    })


def added_lines(path: Path) -> list[tuple[int, str]]:
    rel = path.relative_to(ROOT).as_posix()
    tracked = subprocess.run(
        ["git", "ls-files", "--error-unmatch", "--", rel],
        cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
    ).returncode == 0
    if not tracked:
        return [
            (number, line)
            for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1)
        ]

    diff = subprocess.run(
        ["git", "diff", "--unified=0", "--no-color", "--", rel],
        cwd=ROOT, capture_output=True, text=True,
        encoding="utf-8", errors="replace", check=True,
    ).stdout.splitlines()
    result: list[tuple[int, str]] = []
    new_line = 0
    for line in diff:
        if line.startswith("@@"):
            match = re.search(r"\+(\d+)", line)
            new_line = int(match.group(1)) if match else 0
            continue
        if line.startswith("+") and not line.startswith("+++"):
            result.append((new_line, line[1:]))
            new_line += 1
        elif line.startswith(" "):
            new_line += 1
    return result


def is_allowed(path: Path) -> bool:
    try:
        path.relative_to(PROTOCOL_DIR)
        return True
    except ValueError:
        return False


def scan(path: Path) -> list[str]:
    findings: list[str] = []
    for number, line in added_lines(path):
        code = code_only(line)
        if "protocol-data-exception:" in line:
            continue
        for match in HEX.finditer(code):
            literal = match.group(0)
            if literal.lower() == "0xff":
                continue
            findings.append(
                f"{path.relative_to(ROOT).as_posix()}:{number}: {literal} 应进 specs/catalog JSON"
            )
    return findings


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--all", action="store_true", help="扫描全部插件源码（会包含存量例外）")
    args = parser.parse_args()
    files = (
        sorted(PLUGIN_ROOT.rglob("*.cs"))
        if args.all
        else [path for path in changed_files() if PLUGIN_ROOT in path.parents]
    )
    findings = [
        finding
        for path in files
        if not is_allowed(path)
        for finding in scan(path)
    ]
    if findings:
        print("发现插件代码里的协议数字常量：")
        print("\n".join(findings))
        return 1
    print(f"protocol hardcode check passed ({len(files)} files)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
