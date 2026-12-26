#!/usr/bin/env python3
"""检查 VigilWatt T1 测试工程架构边界（纯标准库、只读）。"""

from __future__ import annotations

import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CORE_DIR = ROOT / "src" / "VigilWatt.Core"
APP_DIR = ROOT / "src" / "VigilWatt.App"
CAPTURE_DIR = ROOT / "src" / "tests" / "VigilWatt.ProtocolCapture"
CORE_PROJECT = CORE_DIR / "VigilWatt.Core.csproj"
TEST_PROJECT = ROOT / "src" / "tests" / "VigilWatt.Core.Tests" / "VigilWatt.Core.Tests.csproj"
SOLUTION = ROOT / "VigilWatt.sln"
LOGIC_DIR = ROOT / "src" / "VigilWatt.Core.Logic"

EXPECTED_APP_LINKS = {
    APP_DIR / "Services" / "TaskbarDeviceFilter.cs",
    APP_DIR / "Services" / "WidgetCompat.cs",
    APP_DIR / "Services" / "TaskbarLayout.cs",
    APP_DIR / "Services" / "TaskbarBatteryMode.cs",
    APP_DIR / "Services" / "MonitorSelection.cs",
    APP_DIR / "Services" / "ReleaseNotes.cs",
}
EXPECTED_CAPTURE_LINKS = {
    CAPTURE_DIR / "CaptureRecord.cs",
    CAPTURE_DIR / "CaptureRecordFactory.cs",
    CAPTURE_DIR / "UsbCaptureReader.cs",
}
REQUIRED_CORE_RESOURCES = {
    CORE_DIR / "Plugins" / "Vgn" / "vgn-mice.json",
    CORE_DIR / "Plugins" / "Ausdom" / "ausdom-catalog.json",
    CORE_DIR / "Plugins" / "Ksnake" / "ksnake-catalog.json",
    CORE_DIR / "Plugins" / "Langtu" / "langtu-catalog.json",
    CORE_DIR / "Plugins" / "Flydigi" / "flydigi-catalog.json",
    CORE_DIR / "Plugins" / "Atk" / "atk-catalog.json",
    CORE_DIR / "Plugins" / "Aula" / "aula-catalog.json",
    CORE_DIR / "Plugins" / "Vgn" / "vgn-catalog.json",
    CORE_DIR / "DeviceIcons" / "device-icons.json",
    CORE_DIR / "Plugins" / "Betop" / "betop-catalog.json",
    CORE_DIR / "Plugins" / "Betop" / "specs" / "betop.protocols.json",
    CORE_DIR / "Plugins" / "Compx" / "specs" / "compx-shared.identities.json",
    CORE_DIR / "Plugins" / "Logitech" / "logitech-hidpp.json",
    CORE_DIR / "Plugins" / "Mchose" / "mchose-catalog.json",
    CORE_DIR / "Plugins" / "Mchose" / "specs" / "mchose.identities.json",
    CORE_DIR / "Plugins" / "Mchose" / "specs" / "mchose-k7-ultra.protocols.json",
    CORE_DIR / "Plugins" / "Razer" / "razer-catalog.json",
    CORE_DIR / "Plugins" / "Razer" / "specs" / "razer.protocols.json",
    CORE_DIR / "Plugins" / "Rapoo" / "rapoo-catalog.json",
    CORE_DIR / "Plugins" / "Rapoo" / "specs" / "rapoo.protocols.json",
    CORE_DIR / "Plugins" / "Mchose" / "specs" / "mchose.protocols.json",
}


def local_name(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def elements(root: ET.Element, name: str) -> list[ET.Element]:
    return [element for element in root.iter() if local_name(element.tag) == name]


def properties(root: ET.Element) -> dict[str, str]:
    values: dict[str, str] = {}
    for group in elements(root, "PropertyGroup"):
        for child in group:
            values[local_name(child.tag)] = (child.text or "").strip()
    return values


def include_path(project: Path, value: str) -> Path:
    return (project.parent / value.replace("\\", "/")).resolve()


def is_under(path: Path, directory: Path) -> bool:
    try:
        path.relative_to(directory.resolve())
        return True
    except ValueError:
        return False


def relative(path: Path) -> str:
    try:
        return path.resolve().relative_to(ROOT).as_posix()
    except ValueError:
        return str(path)


def check_solution(errors: list[str]) -> None:
    text = SOLUTION.read_text(encoding="utf-8-sig")
    match = re.search(
        r'Project\("\{[^}]+\}"\)\s*=\s*"VigilWatt\.Core\.Tests",\s*"[^"]+",\s*"(\{[^}]+\})"',
        text,
    )
    if not match:
        errors.append("VigilWatt.sln 未找到 VigilWatt.Core.Tests 项目条目")
        return

    guid = match.group(1)
    lines = text.splitlines()
    for configuration in ("Debug", "Release"):
        for key in ("ActiveCfg", "Build.0"):
            prefix = f"{guid}.{configuration}|x64.{key} = "
            actual = [
                line.split("=", 1)[1].strip()
                for line in lines
                if line.strip().startswith(prefix)
            ]
            expected = f"{configuration}|x64"
            if actual != [expected]:
                errors.append(
                    f"VigilWatt.sln 缺少或写错 {configuration}|x64 {key} 映射："
                    f"期望 {expected}，实际 {actual or '缺失'}"
                )


def main() -> int:
    errors: list[str] = []
    try:
        test_root = ET.parse(TEST_PROJECT).getroot()
        core_root = ET.parse(CORE_PROJECT).getroot()
    except (OSError, ET.ParseError) as exc:
        print(f"[FAIL] 无法解析工程文件：{exc}")
        return 1

    test_props = properties(test_root)
    core_props = properties(core_root)
    test_tfm = test_props.get("TargetFramework", "")
    core_tfm = core_props.get("TargetFramework", "")
    expected_tfm = "net8.0-windows10.0.19041.0"

    if test_tfm != core_tfm:
        errors.append(f"测试工程与 Core 的 TargetFramework 不一致：{test_tfm!r} != {core_tfm!r}")
    if test_tfm != expected_tfm:
        errors.append(f"测试工程 TargetFramework 应为 {expected_tfm}，实际 {test_tfm!r}")
    for key in ("TargetPlatformMinVersion", "SupportedOSPlatformVersion"):
        if test_props.get(key) != "10.0.19041.0":
            errors.append(f"测试工程 {key} 应为 10.0.19041.0，实际 {test_props.get(key)!r}")
    if test_props.get("Platforms", "").lower() != "x64":
        errors.append(f"测试工程 Platforms 应为 x64，实际 {test_props.get('Platforms')!r}")
    if test_props.get("PlatformTarget", "").lower() != "x64":
        errors.append(f"测试工程 PlatformTarget 应为 x64，实际 {test_props.get('PlatformTarget')!r}")
    if "x64" not in [part.strip().lower() for part in core_props.get("Platforms", "").split(";")]:
        errors.append(f"Core 工程 Platforms 未声明 x64：{core_props.get('Platforms')!r}")

    project_references = [
        include_path(TEST_PROJECT, element.get("Include", ""))
        for element in elements(test_root, "ProjectReference")
    ]
    if project_references != [CORE_PROJECT.resolve()]:
        errors.append(
            "测试工程必须且只能 ProjectReference 正式 Core："
            f"实际 {[relative(path) for path in project_references]}"
        )

    compile_paths = [
        include_path(TEST_PROJECT, element.get("Include", ""))
        for element in elements(test_root, "Compile")
    ]
    core_compiles = [path for path in compile_paths if is_under(path, CORE_DIR)]
    if core_compiles:
        errors.append(
            "测试工程仍存在 Core Compile Include："
            + ", ".join(relative(path) for path in core_compiles)
        )

    app_links = {path for path in compile_paths if is_under(path, APP_DIR)}
    capture_links = {path for path in compile_paths if is_under(path, CAPTURE_DIR)}
    if app_links != EXPECTED_APP_LINKS:
        errors.append(
            f"App 源码链接应保留 6 条且集合不变，实际 {len(app_links)} 条："
            + ", ".join(sorted(relative(path) for path in app_links))
        )
    if capture_links != EXPECTED_CAPTURE_LINKS:
        errors.append(
            f"ProtocolCapture 源码链接应保留 3 条且集合不变，实际 {len(capture_links)} 条："
            + ", ".join(sorted(relative(path) for path in capture_links))
        )
    expected_links = EXPECTED_APP_LINKS | EXPECTED_CAPTURE_LINKS
    if set(compile_paths) != expected_links or len(compile_paths) != 9:
        errors.append(
            f"测试工程 Compile Include 应恰好为 9 条，实际 {len(compile_paths)} 条："
            + ", ".join(relative(path) for path in compile_paths)
        )

    embedded_paths = [
        include_path(TEST_PROJECT, element.get("Include", ""))
        for element in elements(test_root, "EmbeddedResource")
    ]
    duplicate_core_resources = [path for path in embedded_paths if is_under(path, CORE_DIR)]
    if duplicate_core_resources:
        errors.append(
            f"测试工程重复嵌入 {len(duplicate_core_resources)} 个 Core 资源："
            + ", ".join(relative(path) for path in duplicate_core_resources)
        )

    core_resource_paths = [
        include_path(CORE_PROJECT, element.get("Include", ""))
        for element in elements(core_root, "EmbeddedResource")
    ]
    core_resources = set(core_resource_paths)
    missing_required = REQUIRED_CORE_RESOURCES - core_resources
    if missing_required:
        errors.append(
            "Core 缺少既有生产资源："
            + ", ".join(sorted(relative(path) for path in missing_required))
        )
    if len(core_resource_paths) != len(core_resources):
        errors.append("Core 重复声明 EmbeddedResource")
    invalid_resources = [
        path for path in core_resources
        if not is_under(path, CORE_DIR) or not path.is_file()
    ]
    if invalid_resources:
        errors.append(
            "Core 资源必须是 Core 目录内存在的文件："
            + ", ".join(sorted(relative(path) for path in invalid_resources))
        )

    check_solution(errors)

    if LOGIC_DIR.exists():
        errors.append("不应存在 src/VigilWatt.Core.Logic")

    if errors:
        print("[FAIL] 测试工程架构门禁未通过：")
        for error in errors:
            print(f"  - {error}")
        return 1

    print(
        "[OK] 测试工程架构门禁通过：ProjectReference=1，Compile Include=9"
        "（Core=0、App=6、ProtocolCapture=3），重复 Core EmbeddedResource=0，"
        f"Core 资源={len(core_resources)}（既有基线完整、允许新增），"
        "solution Debug/Release x64 映射完整，无 VigilWatt.Core.Logic"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
