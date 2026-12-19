#!/usr/bin/env python3
"""Static release-tree validation for StellarFramework repository projections."""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path
from typing import Dict, Iterable, List, Sequence, Set, Tuple


FORBIDDEN_GENERAL_ASSEMBLY_TOKENS = (
    "StellarFramework.GridKit",
    "StellarFramework.PathKit",
    "StellarFramework.SpatialKit",
    "StellarFramework.SimulationKit",
    "StellarFramework.WorldKit",
    "StellarFramework.WorldGenKit",
    "StellarFramework.PlacementKit",
    "StellarFramework.FlowKit",
    "StellarFramework.ToolsHub.WorldFramework",
)

FORBIDDEN_EXTENSIONS_ASSEMBLY_TOKENS = (
    "StellarFramework.ResKit.CodeUpdate.HybridCLR",
    "StellarFramework.ToolsHub.ResKit.CodeUpdate.HybridCLR",
    "StellarFramework.ToolsHub.HotUpdatePublisher",
)

MAINTAINER_ONLY_GENERAL_PATHS = (
    "Assets/docs",
    "Assets/StellarFramework/Tests",
    "Assets/StellarFrameworkVerification",
    "Assets/StellarFramework/Editor/Verification",
    "Assets/StellarFramework/Editor/StellarToolsHub/Modules/DevTools",
    "Assets/StellarFramework/FrameworkDoc/09-Development",
    "Assets/GameHotUpdate",
    "Assets/HotUpdatePublisherConsumerE2E",
    "Tools/AndroidVerification",
)

REQUIRED_GENERAL_AI_SKILLS = (
    ".agents/skills/stellarframework-core/SKILL.md",
    ".agents/skills/stellarframework-core/scripts/inspect_project.py",
    ".agents/skills/stellarframework-core/scripts/scaffold_module.py",
    ".agents/skills/stellarframework-core/scripts/audit_framework_usage.py",
    ".agents/skills/stellarframework-ui/SKILL.md",
    ".agents/skills/stellarframework-ui/scripts/uikit_helper.py",
    ".agents/skills/stellarframework-ui/scripts/ui_adaptation_localization_helper.py",
    ".agents/skills/stellarframework-resources-hotupdate/SKILL.md",
    ".agents/skills/stellarframework-resources-hotupdate/scripts/reskit_helper.py",
    ".agents/skills/stellarframework-gameplay-services/SKILL.md",
    ".agents/skills/stellarframework-gameplay-services/scripts/httpkit_helper.py",
    ".agents/skills/stellarframework-gameplay-services/scripts/data_kits_helper.py",
    ".agents/skills/stellarframework-gameplay-services/scripts/runtime_kits_helper.py",
    ".agents/skills/stellarframework-integration-and-security/SKILL.md",
    ".agents/skills/stellarframework-integration-and-security/scripts/security_and_integration_audit.py",
    ".agents/skills/stellarframework-setup-and-diagnostics/SKILL.md",
    ".agents/skills/stellarframework-setup-and-diagnostics/scripts/unity_control.py",
)


class ValidationError(RuntimeError):
    pass


def load_json(path: Path) -> dict:
    try:
        with path.open("r", encoding="utf-8-sig") as stream:
            return json.load(stream)
    except (OSError, json.JSONDecodeError) as exc:
        raise ValidationError(f"Unable to read JSON {path}: {exc}") from exc


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValidationError(message)


def is_hidden_tilde_path(path: Path) -> bool:
    return any(part.endswith("~") for part in path.parts)


def iter_asmdefs(root: Path) -> Iterable[Path]:
    assets = root / "Assets"
    if not assets.exists():
        return ()
    return tuple(p for p in assets.rglob("*.asmdef") if not is_hidden_tilde_path(p))


def read_asmdefs(root: Path) -> Dict[str, Tuple[Path, Sequence[str]]]:
    result: Dict[str, Tuple[Path, Sequence[str]]] = {}
    for path in iter_asmdefs(root):
        document = load_json(path)
        name = str(document.get("name", "")).strip()
        require(bool(name), f"Assembly definition has no name: {path}")
        require(name not in result, f"Duplicate asmdef name '{name}': {result.get(name)} and {path}")
        references = tuple(str(item) for item in (document.get("references", []) or []))
        result[name] = (path, references)
    return result


def local_stellar_reference(reference: str) -> bool:
    return not reference.startswith("GUID:") and (
        reference == "StellarFramework" or reference.startswith("StellarFramework.")
    )


def validate_local_asmdef_closure(root: Path) -> int:
    assemblies = read_asmdefs(root)
    unresolved: List[str] = []
    for assembly_name, (path, references) in assemblies.items():
        for reference in references:
            if local_stellar_reference(reference) and reference not in assemblies:
                unresolved.append(f"{assembly_name} -> {reference} ({path})")
    require(not unresolved, "Unresolved local StellarFramework asmdef references: " + "; ".join(unresolved))
    return len(assemblies)


def validate_meta_completeness(root: Path) -> Tuple[int, int]:
    assets = root / "Assets"
    if not assets.exists():
        return 0, 0
    missing: List[str] = []
    file_count = 0
    directory_count = 0
    for path in assets.rglob("*"):
        if path.name.endswith(".meta") or is_hidden_tilde_path(path):
            continue
        relative = path.relative_to(root).as_posix()
        if path.is_dir():
            directory_count += 1
        else:
            file_count += 1
        meta = Path(str(path) + ".meta")
        if not meta.exists():
            missing.append(relative)
    require(not missing, "Assets missing .meta files: " + ", ".join(missing[:30]))
    return file_count, directory_count


def validate_release_manifest(root: Path, product: str, source_commit: str | None) -> dict:
    path = root / "RELEASE-MANIFEST.json"
    require(path.exists(), f"Release manifest missing: {path}")
    manifest = load_json(path)
    require(manifest.get("schemaVersion") == 1, f"Unsupported release manifest schema in {path}")
    require(manifest.get("product") == product, f"Unexpected release product in {path}")
    require(manifest.get("sourceRepository") == "StarrDream/StellarFramework.Dev",
            f"Unexpected sourceRepository in {path}")
    if source_commit:
        require(manifest.get("sourceCommit") == source_commit,
                f"Release manifest does not match requested source commit {source_commit}")
    return manifest


def validate_required_upm(manifest: dict) -> Dict[str, str]:
    dependencies = manifest.get("requiredUpm")
    require(isinstance(dependencies, dict), "Release manifest must declare exact requiredUpm package specs.")
    require(
        all(isinstance(name, str) and name.strip() and isinstance(spec, str) and spec.strip()
            for name, spec in dependencies.items()),
        "Release manifest requiredUpm must map package ids to non-empty package specs.",
    )
    return dependencies


def validate_general(root: Path, source_commit: str | None) -> dict:
    require(root.exists(), f"General root not found: {root}")
    manifest = validate_release_manifest(root, "StellarFramework", source_commit)
    for relative in MAINTAINER_ONLY_GENERAL_PATHS:
        require(not (root / relative).exists(), f"Maintainer-only path leaked into General: {relative}")

    packages = load_json(root / "Packages/manifest.json")
    dependency_specs = packages.get("dependencies") or {}
    dependencies = set(dependency_specs)
    required_upm = validate_required_upm(manifest)
    profile_ids = set(manifest.get("profileIds") or [])
    require({"reskit.codeupdate.hybridclr", "reskit.codeupdate.hybridclr.tools"}.issubset(profile_ids),
            "General release must include the ResKit HybridCLR code-update provider and its Tools profile.")
    require("com.code-philosophy.hybridclr" in required_upm,
            "General release must declare the HybridCLR UPM dependency.")
    require(set(required_upm).issubset(dependencies),
            "General RELEASE-MANIFEST requiredUpm packages are missing from Packages/manifest.json.")
    require(all(dependency_specs.get(package_id) == spec for package_id, spec in required_upm.items()),
            "General RELEASE-MANIFEST requiredUpm specs differ from Packages/manifest.json.")
    require("com.besty.unity-skills" not in dependencies, "UnitySkills leaked into General Packages manifest.")
    require("com.unity.test-framework" not in dependencies,
            "Framework Test Runner leaked into General Packages manifest.")
    require(not packages.get("testables"), "Development testables leaked into General.")
    for source in (root / "Assets").rglob("*.cs"):
        text = source.read_text(encoding="utf-8-sig")
        require(not re.search(r'^\s*using\s+(?:NUnit|UnityEngine\.TestTools|UnityEditor\.TestTools)\b',
                              text, flags=re.MULTILINE),
                f"Framework test code leaked into General: {source.relative_to(root)}")
    for path in (root / "Assets").rglob("*.dll.bytes"):
        require("TestRunner" not in path.name and "Tests" not in path.name and "nunit" not in path.name.lower(),
                f"Test payload leaked into General: {path.relative_to(root)}")
    asset_map = root / "Assets/StellarFramework/Generated/AssetMap/AssetsMap.cs"
    if asset_map.exists():
        for key in re.findall(r'public const string @?\w+ = "(Assets/[^"\r\n]+)";', asset_map.read_text(encoding="utf-8-sig")):
            require((root / key).is_file(), f"Generated asset key points outside release content: {key}")
    for relative in (
        "Assets/StellarFramework/Runtime/Kits/Reskit/CodeUpdate/HybridCLR/StellarFramework.ResKit.CodeUpdate.HybridCLR.asmdef",
        "Assets/StellarFramework/Editor/StellarToolsHub/Modules/ResKit/CodeUpdate/HybridCLR",
        "Assets/StellarFramework/Editor/StellarToolsHub/Modules/HotUpdatePublisher",
        "ProjectSettings/HybridCLRSettings.asset",
    ):
        require((root / relative).exists(), f"HybridCLR core release content missing from General: {relative}")

    require((root / "AGENTS.md").is_file(), "General consumer AGENTS.md missing at repository root.")
    for relative_skill in REQUIRED_GENERAL_AI_SKILLS:
        require((root / relative_skill).is_file(), f"General AI skill missing: {relative_skill}")

    upm_package_path = root / "Assets/StellarFramework/package.json"
    require(upm_package_path.exists(), "General UPM package.json missing: Assets/StellarFramework/package.json")
    upm_package = load_json(upm_package_path)
    require(upm_package.get("name") == "com.starrdream.stellarframework",
            f"Unexpected UPM package name: {upm_package.get('name')}")
    require(upm_package.get("version") == manifest.get("version"),
            "General UPM package.json version differs from RELEASE-MANIFEST.json.")
    require(upm_package.get("license") == "MIT",
            "General UPM package.json must declare MIT license.")
    require((root / "LICENSE").is_file(), "Root MIT LICENSE file missing in General.")
    require((root / "CONTRIBUTING.md").is_file(), "Root CONTRIBUTING.md missing in General.")
    require((root / "SECURITY.md").is_file(), "Root SECURITY.md missing in General.")
    require((root / "CHANGELOG.md").is_file(), "Root CHANGELOG.md missing in General.")
    require((root / ".github/ISSUE_TEMPLATE/bug_report.yml").is_file(), "GitHub bug_report template missing in General.")
    require((root / ".github/ISSUE_TEMPLATE/feature_request.yml").is_file(), "GitHub feature_request template missing in General.")
    require((root / ".github/PULL_REQUEST_TEMPLATE.md").is_file(), "GitHub PR template missing in General.")
    require((root / ".github/assets/stellarframework-banner.jpg").is_file(), "README banner asset missing in General.")
    require((root / "Assets/StellarFramework/LICENSE.md").is_file(), "UPM Assets/StellarFramework/LICENSE.md missing in General.")
    upm_samples = upm_package.get("samples") or []
    require(any(isinstance(s, dict) and s.get("path") == "Samples~/TankArena" for s in upm_samples),
            "General UPM package.json must declare Samples~/TankArena in 'samples'.")
    require((root / "Assets/StellarFramework/Samples~/TankArena/Scene/FrameworkDemo.unity").is_file(),
            "UPM Sample TankArena scene missing: Assets/StellarFramework/Samples~/TankArena/Scene/FrameworkDemo.unity")
    require((root / "Assets/StellarFramework/Samples~/TankArena/Resources/TankArena/demo-config.json").is_file(),
            "UPM Sample TankArena embedded demo-config.json missing.")
    require(not (root / "Assets/StellarFramework/Samples").exists(),
            "Legacy Assets/StellarFramework/Samples must be projected to Samples~ in General so UPM installs stay clean.")
    upm_deps = upm_package.get("dependencies") or {}
    require(
        all(not str(spec).startswith(("http://", "https://", "git+", "file:")) and ".git" not in str(spec)
            for spec in upm_deps.values()),
        "General UPM package.json dependencies must not contain raw Git/URL specs.",
    )

    assemblies = read_asmdefs(root)
    forbidden = sorted(
        name for name in assemblies
        if any(token in name for token in FORBIDDEN_GENERAL_ASSEMBLY_TOKENS)
    )
    require(not forbidden, "Extension assemblies leaked into General: " + ", ".join(forbidden))
    assembly_count = validate_local_asmdef_closure(root)
    asset_files, asset_dirs = validate_meta_completeness(root)
    return {
        "profile": manifest.get("profile"),
        "assemblies": assembly_count,
        "assetFiles": asset_files,
        "assetDirectories": asset_dirs,
        "packageDependencies": len(dependencies),
    }


def validate_extensions(root: Path, source_commit: str | None) -> dict:
    require(root.exists(), f"Extensions root not found: {root}")
    manifest = validate_release_manifest(root, "StellarFramework.Extensions", source_commit)
    require(not (root / "Packages").exists(), "Extensions must not be published as a standalone Unity project.")
    require(not (root / "ProjectSettings").exists(),
            "Extensions must not carry standalone ProjectSettings.")
    for relative in (
        "Assets/StellarFramework/Tests",
        "Assets/StellarFrameworkVerification",
        "Assets/GameHotUpdate",
        "Assets/HotUpdatePublisherConsumerE2E",
    ):
        require(not (root / relative).exists(), f"Maintainer-only path leaked into Extensions: {relative}")
    require("hotupdate" not in (manifest.get("domains") or []),
            "HotUpdate must not be published as an Extensions domain.")
    require(not ({"hybridclrkit", "hybridclrkit.tools"} & set(manifest.get("profileIds") or [])),
            "HybridCLR profiles must not be published in Extensions.")
    assemblies = read_asmdefs(root)
    require(bool(assemblies), "Extensions contains no asmdefs.")
    forbidden = sorted(
        name for name in assemblies
        if any(token in name for token in FORBIDDEN_EXTENSIONS_ASSEMBLY_TOKENS)
    )
    require(not forbidden, "HotUpdate assemblies leaked into Extensions: " + ", ".join(forbidden))
    asset_files, asset_dirs = validate_meta_completeness(root)
    required_upm = validate_required_upm(manifest)
    require(bool(required_upm), "Extensions release manifest must declare UPM dependencies.")
    require("com.code-philosophy.hybridclr" not in required_upm,
            "HybridCLR UPM dependency must not be declared by Extensions.")
    required_general = manifest.get("requiredGeneralProfileIds") or []
    require(bool(required_general), "Extensions manifest must declare General dependencies.")
    return {
        "assemblies": len(assemblies),
        "assetFiles": asset_files,
        "assetDirectories": asset_dirs,
        "domains": manifest.get("domains") or [],
        "requiredGeneralProfiles": required_general,
        "requiredUpm": required_upm,
    }


def validate_composed(root: Path) -> dict:
    require(root.exists(), f"Composed root not found: {root}")
    assembly_count = validate_local_asmdef_closure(root)
    asset_files, asset_dirs = validate_meta_completeness(root)
    return {
        "assemblies": assembly_count,
        "assetFiles": asset_files,
        "assetDirectories": asset_dirs,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--general-root")
    parser.add_argument("--extensions-root")
    parser.add_argument("--composed-root")
    parser.add_argument("--source-commit")
    args = parser.parse_args()
    require(args.general_root or args.extensions_root or args.composed_root,
            "At least one release root must be supplied.")

    report = {}
    if args.general_root:
        report["general"] = validate_general(Path(args.general_root).resolve(), args.source_commit)
    if args.extensions_root:
        report["extensions"] = validate_extensions(Path(args.extensions_root).resolve(), args.source_commit)
    if args.composed_root:
        report["composed"] = validate_composed(Path(args.composed_root).resolve())

    print(json.dumps({"status": "PASS", **report}, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except ValidationError as exc:
        print(f"RELEASE TREE VALIDATION FAILED: {exc}", file=sys.stderr)
        raise SystemExit(2)
