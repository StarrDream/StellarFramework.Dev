#!/usr/bin/env python3
"""Deterministic repository publisher for StellarFramework.Dev.

The development repository is the only source of truth. This tool projects the
tracked working tree into the two user repositories without moving source inside
the Dev project. It intentionally keeps repository ownership separate from the
existing per-Kit unitypackage catalog.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import posixpath
import re
import shutil
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, Iterable, List, Mapping, Sequence, Set, Tuple


BASE_CATALOG = Path("Assets/StellarFramework/KitCatalog/KitDistributionCatalog.json")
REPOSITORY_CATALOG = Path("Assets/StellarFramework/KitCatalog/RepositoryReleaseCatalog.json")
GENERAL_README_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.README.md")
GENERAL_README_EN_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.README_EN.md")
GENERAL_AGENTS_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.AGENTS.md")
GENERAL_CONTRIBUTING_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.CONTRIBUTING.md")
GENERAL_SECURITY_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.SECURITY.md")
GENERAL_CHANGELOG_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.CHANGELOG.md")
GENERAL_GITHUB_TEMPLATE_DIR = Path("Tools/RepositoryPublisher/Templates/github")
GENERAL_GITHUB_STATIC_FILES = (
    ("ISSUE_TEMPLATE/bug_report.yml", ".github/ISSUE_TEMPLATE/bug_report.yml"),
    ("ISSUE_TEMPLATE/feature_request.yml", ".github/ISSUE_TEMPLATE/feature_request.yml"),
    ("ISSUE_TEMPLATE/config.yml", ".github/ISSUE_TEMPLATE/config.yml"),
    ("PULL_REQUEST_TEMPLATE.md", ".github/PULL_REQUEST_TEMPLATE.md"),
    ("assets/stellarframework-banner.jpg", ".github/assets/stellarframework-banner.jpg"),
)
LICENSE_SOURCE = Path("LICENSE")
EXTENSIONS_README_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.Extensions.README.md")
EXTENSIONS_README_EN_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.Extensions.README_EN.md")
GENERAL_GITIGNORE_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.gitignore")
EXTENSIONS_GITIGNORE_TEMPLATE = Path("Tools/RepositoryPublisher/Templates/StellarFramework.Extensions.gitignore")
PUBLISHER_SCRIPT = Path("Tools/RepositoryPublisher/publish_repositories.py")


class ReleaseError(RuntimeError):
    pass


@dataclass(frozen=True)
class ProductPlan:
    product: str
    repository: str
    profile_ids: Tuple[str, ...]
    include_roots: Tuple[str, ...]
    exclude_roots: Tuple[str, ...]
    required_general_profiles: Tuple[str, ...]
    domains: Tuple[str, ...]


def run_git(source_root: Path, *args: str) -> str:
    result = subprocess.run(
        ["git", "-C", str(source_root), *args],
        check=False,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if result.returncode != 0:
        raise ReleaseError(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.stdout.strip()


def require_committed_sources(source_root: Path, paths: Iterable[str]) -> None:
    """Fail closed when release inputs differ from the source commit in the manifest.

    Release output is assembled from the working tree, while sourceCommit identifies
    HEAD. Checking every copied asset and generator input prevents a release from
    silently containing bytes that cannot be recovered from that commit.
    """
    checked = tuple(sorted({norm(path) for path in paths}))
    if not checked:
        return
    result = subprocess.run(
        ["git", "-C", str(source_root), "diff", "--name-only", "-z", "HEAD"],
        check=False,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )
    if result.returncode != 0:
        error = result.stderr.decode("utf-8", "replace").strip()
        raise ReleaseError(f"Unable to verify release source files against HEAD: {error}")
    checked_set = set(checked)
    changed = [
        path.decode("utf-8", "surrogateescape")
        for path in result.stdout.split(b"\0")
        if path and norm(path.decode("utf-8", "surrogateescape")) in checked_set
    ]
    if not changed:
        return
    preview = ", ".join(changed[:20])
    suffix = " ..." if len(changed) > 20 else ""
    raise ReleaseError(
        "Release source differs from sourceCommit (HEAD). Commit or discard the listed changes before publishing: "
        + preview + suffix
    )


def load_json(path: Path) -> dict:
    try:
        with path.open("r", encoding="utf-8-sig") as stream:
            return json.load(stream)
    except (OSError, json.JSONDecodeError) as exc:
        raise ReleaseError(f"Unable to read JSON {path}: {exc}") from exc


def norm(path: str) -> str:
    return path.replace("\\", "/").strip("/")


def is_inside(path: str, root: str) -> bool:
    path = norm(path)
    root = norm(root)
    return path == root or path.startswith(root + "/")


def is_excluded(path: str, roots: Iterable[str]) -> bool:
    path = norm(path)
    for root in roots:
        root = norm(root)
        if is_inside(path, root) or path == root + ".meta":
            return True
    return False


def tracked_files(source_root: Path) -> Tuple[str, ...]:
    raw = subprocess.run(
        ["git", "-C", str(source_root), "ls-files", "-z"],
        check=False,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )
    if raw.returncode != 0:
        raise ReleaseError(raw.stderr.decode("utf-8", "replace"))
    return tuple(
        item.decode("utf-8", "surrogateescape")
        for item in raw.stdout.split(b"\0")
        if item
    )


def committed_files(source_root: Path) -> Tuple[str, ...]:
    raw = subprocess.run(
        ["git", "-C", str(source_root), "ls-tree", "-r", "--name-only", "-z", "HEAD"],
        check=False,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )
    if raw.returncode != 0:
        raise ReleaseError(raw.stderr.decode("utf-8", "replace"))
    return tuple(
        item.decode("utf-8", "surrogateescape")
        for item in raw.stdout.split(b"\0")
        if item
    )


def profile_roots(profile: Mapping[str, object]) -> List[str]:
    roots: List[str] = []
    for key in ("sourcePaths", "documentationPaths"):
        for value in profile.get(key, []) or []:
            roots.append(str(value))
    source_root = profile.get("sourceRoot")
    if source_root:
        roots.append(str(source_root))
    return roots


def add_root_and_meta(selected: Set[str], all_files: Sequence[str], root: str) -> None:
    root = norm(root)
    for path in all_files:
        if is_inside(path, root) or path == root + ".meta":
            selected.add(path)


def resolve_dependency_closure(profile_ids: Iterable[str], profiles: Mapping[str, dict]) -> Set[str]:
    resolved: Set[str] = set()
    visiting: Set[str] = set()

    def visit(profile_id: str) -> None:
        if profile_id in resolved:
            return
        if profile_id in visiting:
            raise ReleaseError(f"Circular distribution dependency at {profile_id}")
        if profile_id not in profiles:
            raise ReleaseError(f"Unknown distribution profile {profile_id}")
        visiting.add(profile_id)
        for dependency in profiles[profile_id].get("requiredProfileIds", []) or []:
            visit(str(dependency))
        visiting.remove(profile_id)
        resolved.add(profile_id)

    for item in profile_ids:
        visit(item)
    return resolved


def validate_catalogs(base: dict, release: dict) -> Tuple[Dict[str, dict], Set[str], Dict[str, str]]:
    if release.get("schemaVersion") != 1:
        raise ReleaseError("Repository release catalog schemaVersion must be 1.")
    profiles = {str(item["id"]): item for item in base.get("profiles", [])}
    if not profiles:
        raise ReleaseError("Base distribution catalog contains no profiles.")

    owner: Dict[str, str] = {}
    general_ids = {str(item) for item in release["general"].get("profileIds", [])}
    for profile_id in general_ids:
        owner[profile_id] = "general"

    for domain in release["extensions"].get("domains", []):
        domain_id = str(domain["id"])
        for raw_profile_id in domain.get("profileIds", []):
            profile_id = str(raw_profile_id)
            if profile_id in owner:
                raise ReleaseError(f"Profile {profile_id} is assigned more than once.")
            owner[profile_id] = f"extensions.{domain_id}"

    missing = sorted(set(profiles) - set(owner))
    unknown = sorted(set(owner) - set(profiles))
    if missing or unknown:
        raise ReleaseError(f"Repository ownership mismatch. missing={missing}, unknown={unknown}")

    for profile_id in sorted(general_ids):
        closure = resolve_dependency_closure([profile_id], profiles)
        illegal = sorted(item for item in closure if owner[item].startswith("extensions."))
        if illegal:
            raise ReleaseError(
                f"General profile {profile_id} depends on extension profiles: {', '.join(illegal)}"
            )

    return profiles, general_ids, owner


def collect_plan(source_root: Path, base: dict, release: dict, product: str) -> ProductPlan:
    profiles, general_ids, owner = validate_catalogs(base, release)
    if product == "general":
        config = release["general"]
        profile_ids = tuple(str(item) for item in config.get("profileIds", []))
        include_roots = list(config.get("extraIncludePaths", []) or [])
        for profile_id in profile_ids:
            include_roots.extend(profile_roots(profiles[profile_id]))
        return ProductPlan(
            product="StellarFramework",
            repository=str(config["repository"]),
            profile_ids=tuple(sorted(profile_ids)),
            include_roots=tuple(sorted(set(map(norm, include_roots)))),
            exclude_roots=tuple(sorted(set(map(norm, config.get("excludePaths", []) or [])))),
            required_general_profiles=(),
            domains=(),
        )

    if product != "extensions":
        raise ReleaseError(f"Unknown product {product}")

    config = release["extensions"]
    profile_ids: List[str] = []
    include_roots = list(config.get("extraIncludePaths", []) or [])
    domains: List[str] = []
    required_general: Set[str] = set()
    for domain in config.get("domains", []):
        domain_id = str(domain["id"])
        domains.append(domain_id)
        domain_profiles = [str(item) for item in domain.get("profileIds", [])]
        profile_ids.extend(domain_profiles)
        include_roots.extend(domain.get("extraIncludePaths", []) or [])
        for profile_id in domain_profiles:
            include_roots.extend(profile_roots(profiles[profile_id]))
        closure = resolve_dependency_closure(domain_profiles, profiles)
        required_general.update(item for item in closure if item in general_ids)

    return ProductPlan(
        product="StellarFramework.Extensions",
        repository=str(config["repository"]),
        profile_ids=tuple(sorted(set(profile_ids))),
        include_roots=tuple(sorted(set(map(norm, include_roots)))),
        exclude_roots=tuple(sorted(set(map(norm, config.get("excludePaths", []) or [])))),
        required_general_profiles=tuple(sorted(required_general)),
        domains=tuple(domains),
    )


def collect_files(source_root: Path, plan: ProductPlan) -> Tuple[str, ...]:
    return select_files(tracked_files(source_root), plan)


def select_files(all_files: Sequence[str], plan: ProductPlan) -> Tuple[str, ...]:
    all_file_set = set(all_files)
    selected: Set[str] = set()
    for root in plan.include_roots:
        add_root_and_meta(selected, all_files, root)
    selected = {path for path in selected if not is_excluded(path, plan.exclude_roots)}

    # Unity serializes folder GUIDs in .meta files too. A profile may start below
    # Assets/StellarFramework, so copying only the selected root's own .meta file
    # is insufficient: every ancestor folder between the asset and Assets must
    # retain its original GUID as well.
    ancestor_meta: Set[str] = set()
    for path in tuple(selected):
        parent = posixpath.dirname(norm(path))
        while parent and parent != "Assets":
            meta_path = parent + ".meta"
            if meta_path in all_file_set and not is_excluded(meta_path, plan.exclude_roots):
                ancestor_meta.add(meta_path)
            parent = posixpath.dirname(parent)
    selected.update(ancestor_meta)
    return tuple(sorted(selected))


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def render_template(path: Path, values: Mapping[str, str]) -> str:
    text = path.read_text(encoding="utf-8")
    for key, value in values.items():
        text = text.replace("{{" + key + "}}", value)
    return text


def write_text(path: Path, content: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(content.replace("\r\n", "\n"), encoding="utf-8", newline="\n")


def clean_target(target: Path) -> None:
    target.mkdir(parents=True, exist_ok=True)
    for child in target.iterdir():
        if child.name == ".git":
            continue
        if child.is_dir() and not child.is_symlink():
            shutil.rmtree(child)
        else:
            child.unlink()


def copy_files(source_root: Path, target: Path, files: Sequence[str]) -> None:
    for relative in files:
        source = source_root / relative
        destination = target / relative
        if not source.exists():
            raise ReleaseError(f"Selected source does not exist: {relative}")
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, destination)


def trim_asset_map(target: Path, files: Sequence[str]) -> None:
    """Project generated Dev keys onto the assets actually shipped in this release."""
    path = target / "Assets/StellarFramework/Generated/AssetMap/AssetsMap.cs"
    if not path.exists():
        return
    shipped = set(files)
    text = path.read_text(encoding="utf-8-sig")
    text = re.sub(
        r'^\s*public const string @?\w+ = "(Assets/[^"\r\n]+)";[^\r\n]*\r?\n',
        lambda match: match.group(0) if match.group(1) in shipped else "",
        text, flags=re.MULTILINE,
    )
    empty_class = r'\s*public static class (?!AssetsMap\b)@?\w+\s*\{\s*\}'
    while True:
        trimmed = re.sub(empty_class, "", text)
        if trimmed == text:
            break
        text = trimmed
    write_text(path, text)


def required_upm_manifest(source_root: Path, base: dict, plan: ProductPlan) -> Dict[str, str]:
    profiles = {str(item["id"]): item for item in base["profiles"]}
    closure = resolve_dependency_closure(plan.profile_ids, profiles)
    required_upm_ids = {
        str(package_id)
        for profile_id in closure
        for package_id in profiles[profile_id].get("requiredUpm", []) or []
    }
    source_manifest = load_json(source_root / "Packages/manifest.json")
    source_dependencies = source_manifest.get("dependencies", {}) or {}
    missing = sorted(required_upm_ids - set(source_dependencies))
    if missing:
        raise ReleaseError(f"Release profiles require UPM dependencies missing from Dev package manifest: {missing}")
    return {package_id: str(source_dependencies[package_id]) for package_id in sorted(required_upm_ids)}


GENERAL_UPM_PACKAGE_NAME = "com.starrdream.stellarframework"
GENERAL_UPM_PACKAGE_PATH = "Assets/StellarFramework/package.json"
GENERAL_UPM_PACKAGE_META_GUID = "8a6c4e1b9f2d4c7ea10b5d3f7c8e9a21"
GENERAL_UPM_LICENSE_PATH = "Assets/StellarFramework/LICENSE.md"
GENERAL_UPM_LICENSE_META_GUID = "9b7d5f2c0e3a4d8fb21c6e4a8d9f0b32"
GENERAL_SAMPLE_SOURCE_PREFIX = "Assets/StellarFramework/Samples/TankArena"
GENERAL_SAMPLE_UPM_PREFIX = "Assets/StellarFramework/Samples~/TankArena"
GENERAL_SAMPLE_CONFIG_SRC = "Assets/StreamingAssets/TankArena/demo-config.json"
GENERAL_SAMPLE_CONFIG_DST = "Assets/StellarFramework/Samples~/TankArena/Resources/TankArena/demo-config.json"
GENERAL_SAMPLE_CONFIG_META_GUID = "7c5e3a1d8b4f4a6ea90c2d5e6f8b1c43"


def build_general_upm_package_json(source_root: Path, base: dict, plan: ProductPlan, release_version: str) -> dict:
    """Build a Unity UPM package.json for `?path=/Assets/StellarFramework` Git installation.

    Unity UPM forbids Git URLs inside a package's own `dependencies` block, so only
    registry-resolvable packages go into `dependencies`; Git UPM dependencies are
    preserved in `RELEASE-MANIFEST.json` and documented for consumer `manifest.json`.
    """
    required_upm = required_upm_manifest(source_root, base, plan)
    registry_deps = {
        package_id: spec
        for package_id, spec in sorted(required_upm.items())
        if not spec.startswith(("http://", "https://", "git+", "file:")) and ".git" not in spec
    }
    return {
        "name": GENERAL_UPM_PACKAGE_NAME,
        "version": release_version,
        "displayName": "StellarFramework",
        "description": "Out-of-the-box modular C# framework for Unity with MSV architecture, standalone Kits (UIKit, ResKit, UIAdaptationKit, LocalizationKit, AudioKit, PoolKit, SaveKit, SettingsKit, ConfigKit, HttpKit), ToolsHub, and optional AI Skills.",
        "unity": "2022.3",
        "license": "MIT",
        "licensesUrl": f"https://github.com/{plan.repository}/blob/main/LICENSE",
        "documentationUrl": f"https://github.com/{plan.repository}",
        "changelogUrl": f"https://github.com/{plan.repository}/releases",
        "author": {
            "name": "StarrDream",
            "url": f"https://github.com/{plan.repository}",
        },
        "keywords": [
            "unity",
            "framework",
            "msv",
            "uikit",
            "reskit",
            "localization",
            "hotupdate",
            "ai-skills",
        ],
        "samples": [
            {
                "displayName": "Tank Arena (Framework Demo)",
                "description": "Playable MSV + UIKit + ResKit + AudioKit + SaveKit + ConfigKit + LocalizationKit + UIAdaptationKit case study. Import via Package Manager Samples tab, open Scene/FrameworkDemo.unity to play, or delete Assets/Samples/StellarFramework/ anytime to remove.",
                "path": "Samples~/TankArena",
            }
        ],
        "dependencies": registry_deps,
    }


def render_text_asset_meta(guid: str) -> str:
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "TextScriptImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def build_general_manifest(source_root: Path, base: dict, plan: ProductPlan) -> dict:
    required_upm = required_upm_manifest(source_root, base, plan)
    source_manifest = load_json(source_root / "Packages/manifest.json")
    source_dependencies = source_manifest.get("dependencies", {}) or {}
    dependencies = {
        package_id: version
        for package_id, version in source_dependencies.items()
        if package_id.startswith("com.unity.modules.") or package_id in required_upm
    }
    missing = sorted(set(required_upm) - set(dependencies))
    if missing:
        raise ReleaseError(f"General package manifest is missing UPM dependencies: {missing}")
    return {"dependencies": dict(sorted(dependencies.items()))}


def write_release_manifest(
    target: Path,
    plan: ProductPlan,
    source_repository: str,
    source_commit: str,
    release_version: str,
    validation: str,
    required_upm: Mapping[str, str],
    files: Sequence[str],
) -> None:
    manifest = {
        "schemaVersion": 1,
        "product": plan.product,
        "version": release_version,
        "repository": plan.repository,
        "sourceRepository": source_repository,
        "sourceCommit": source_commit,
        "profile": "General" if plan.product == "StellarFramework" else "Extensions",
        "domains": list(plan.domains),
        "profileIds": list(plan.profile_ids),
        "requiredGeneralProfileIds": list(plan.required_general_profiles),
        "requiredUpm": dict(sorted(required_upm.items())),
        "validation": validation,
        "fileCount": len(files),
    }
    write_text(target / "RELEASE-MANIFEST.json", json.dumps(manifest, ensure_ascii=False, indent=2) + "\n")


def write_product_files(
    source_root: Path,
    target: Path,
    base: dict,
    release: dict,
    plan: ProductPlan,
    source_commit: str,
    validation: str,
) -> Tuple[str, ...]:
    files = collect_files(source_root, plan)
    clean_target(target)
    if plan.product == "StellarFramework":
        # Project Samples/TankArena into UPM-native Samples~/TankArena so default UPM
        # installations stay clean and users can Import / Remove TankArena from Package Manager.
        projected_files: List[str] = []
        for relative in files:
            norm_rel = norm(relative)
            if norm_rel in (
                "Assets/StellarFramework/Samples.meta",
                "Assets/StellarFramework/Samples/TankArena.meta",
                "Assets/StellarFramework/Samples/README.md",
                "Assets/StellarFramework/Samples/README.md.meta",
            ):
                continue
            if norm_rel.startswith(GENERAL_SAMPLE_SOURCE_PREFIX + "/"):
                dest_rel = GENERAL_SAMPLE_UPM_PREFIX + norm_rel[len(GENERAL_SAMPLE_SOURCE_PREFIX):]
                source = source_root / norm_rel
                destination = target / dest_rel
                if not source.exists():
                    raise ReleaseError(f"Selected source does not exist: {norm_rel}")
                destination.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(source, destination)
                projected_files.append(dest_rel)
                continue
            source = source_root / norm_rel
            destination = target / norm_rel
            if not source.exists():
                raise ReleaseError(f"Selected source does not exist: {norm_rel}")
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source, destination)
            projected_files.append(norm_rel)

        # Embed demo-config.json inside Samples~/TankArena/Resources/TankArena/ so imported UPM sample is self-contained.
        demo_cfg_src = source_root / GENERAL_SAMPLE_CONFIG_SRC
        if demo_cfg_src.is_file():
            demo_cfg_dst = target / GENERAL_SAMPLE_CONFIG_DST
            demo_cfg_dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(demo_cfg_src, demo_cfg_dst)
            write_text(target / (GENERAL_SAMPLE_CONFIG_DST + ".meta"), render_text_asset_meta(GENERAL_SAMPLE_CONFIG_META_GUID))
            projected_files.extend([GENERAL_SAMPLE_CONFIG_DST, GENERAL_SAMPLE_CONFIG_DST + ".meta"])

        files = tuple(sorted(set(projected_files)))
    else:
        copy_files(source_root, target, files)
    trim_asset_map(target, files)

    values = {
        "SOURCE_COMMIT": source_commit,
        "RELEASE_VERSION": str(release["releaseVersion"]),
    }
    if plan.product == "StellarFramework":
        license_text = (source_root / LICENSE_SOURCE).read_text(encoding="utf-8")
        write_text(target / "README.md", render_template(source_root / GENERAL_README_TEMPLATE, values))
        write_text(target / "README_EN.md", render_template(source_root / GENERAL_README_EN_TEMPLATE, values))
        write_text(target / "AGENTS.md", render_template(source_root / GENERAL_AGENTS_TEMPLATE, values))
        write_text(target / "CONTRIBUTING.md", render_template(source_root / GENERAL_CONTRIBUTING_TEMPLATE, values))
        write_text(target / "SECURITY.md", render_template(source_root / GENERAL_SECURITY_TEMPLATE, values))
        write_text(target / "CHANGELOG.md", render_template(source_root / GENERAL_CHANGELOG_TEMPLATE, values))
        for src_rel, dst_rel in GENERAL_GITHUB_STATIC_FILES:
            src_path = source_root / GENERAL_GITHUB_TEMPLATE_DIR / src_rel
            dst_path = target / dst_rel
            if not src_path.is_file():
                raise ReleaseError(f"Missing GitHub template asset: {src_path}")
            dst_path.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src_path, dst_path)
        write_text(target / "LICENSE", license_text)
        write_text(target / GENERAL_UPM_LICENSE_PATH, license_text)
        write_text(target / (GENERAL_UPM_LICENSE_PATH + ".meta"), render_text_asset_meta(GENERAL_UPM_LICENSE_META_GUID))
        write_text(target / ".gitignore", (source_root / GENERAL_GITIGNORE_TEMPLATE).read_text(encoding="utf-8"))
        package_manifest = build_general_manifest(source_root, base, plan)
        write_text(target / "Packages/manifest.json", json.dumps(package_manifest, indent=2) + "\n")
        upm_package = build_general_upm_package_json(source_root, base, plan, str(release["releaseVersion"]))
        write_text(target / GENERAL_UPM_PACKAGE_PATH, json.dumps(upm_package, ensure_ascii=False, indent=2) + "\n")
        write_text(target / (GENERAL_UPM_PACKAGE_PATH + ".meta"), render_text_asset_meta(GENERAL_UPM_PACKAGE_META_GUID))
    else:
        write_text(target / "README.md", render_template(source_root / EXTENSIONS_README_TEMPLATE, values))
        write_text(target / "README_EN.md", render_template(source_root / EXTENSIONS_README_EN_TEMPLATE, values))
        write_text(target / ".gitignore", (source_root / EXTENSIONS_GITIGNORE_TEMPLATE).read_text(encoding="utf-8"))

    final_files = list(files) + ["README.md", "README_EN.md", ".gitignore", "RELEASE-MANIFEST.json"]
    if plan.product == "StellarFramework":
        final_files.extend([
            "AGENTS.md",
            "CONTRIBUTING.md",
            "SECURITY.md",
            "CHANGELOG.md",
            "LICENSE",
            GENERAL_UPM_LICENSE_PATH,
            GENERAL_UPM_LICENSE_PATH + ".meta",
            "Packages/manifest.json",
            GENERAL_UPM_PACKAGE_PATH,
            GENERAL_UPM_PACKAGE_PATH + ".meta",
        ])
        final_files.extend(dst_rel for _, dst_rel in GENERAL_GITHUB_STATIC_FILES)
    write_release_manifest(
        target,
        plan,
        str(release["sourceRepository"]),
        source_commit,
        str(release["releaseVersion"]),
        validation,
        required_upm_manifest(source_root, base, plan),
        tuple(sorted(set(final_files))),
    )
    return tuple(sorted(set(final_files)))


def release_inputs(source_root: Path, plan: ProductPlan, files: Sequence[str]) -> Set[str]:
    inputs = set(files)
    # Include the HEAD selection as well as the current index selection. This
    # catches staged deletions, which disappear from `git ls-files` but would
    # otherwise make the release differ from sourceCommit.
    inputs.update(select_files(committed_files(source_root), plan))
    inputs.update((str(BASE_CATALOG), str(REPOSITORY_CATALOG), str(PUBLISHER_SCRIPT)))
    if plan.product == "StellarFramework":
        inputs.update((
            str(GENERAL_README_TEMPLATE),
            str(GENERAL_README_EN_TEMPLATE),
            str(GENERAL_AGENTS_TEMPLATE),
            str(GENERAL_CONTRIBUTING_TEMPLATE),
            str(GENERAL_SECURITY_TEMPLATE),
            str(GENERAL_CHANGELOG_TEMPLATE),
            str(LICENSE_SOURCE),
            str(GENERAL_GITIGNORE_TEMPLATE),
            "Packages/manifest.json",
        ))
        inputs.update(
            str(GENERAL_GITHUB_TEMPLATE_DIR / src_rel)
            for src_rel, _ in GENERAL_GITHUB_STATIC_FILES
        )
    else:
        inputs.update((
            str(EXTENSIONS_README_TEMPLATE),
            str(EXTENSIONS_README_EN_TEMPLATE),
            str(EXTENSIONS_GITIGNORE_TEMPLATE),
        ))
    return inputs


def verify_target_remote(target: Path, expected_repository: str) -> None:
    if not (target / ".git").exists():
        return
    remote = run_git(target, "remote", "get-url", "origin")
    expected_suffix = expected_repository.replace("\\", "/") + ".git"
    normalized = remote.replace("\\", "/")
    if not normalized.endswith(expected_suffix) and not normalized.endswith(expected_repository.replace("\\", "/")):
        raise ReleaseError(f"Target remote mismatch: expected {expected_repository}, got {remote}")


def verify_no_extension_assemblies_in_general(target: Path, extension_profiles: Iterable[str], base: dict) -> None:
    profiles = {str(item["id"]): item for item in base["profiles"]}
    forbidden_roots: Set[str] = set()
    for profile_id in extension_profiles:
        forbidden_roots.update(profile_roots(profiles[profile_id]))
    existing = []
    for root in forbidden_roots:
        root_path = target / norm(root)
        if root_path.exists():
            existing.append(norm(root))
    if existing:
        raise ReleaseError(f"General release leaked extension roots: {sorted(existing)}")


def dry_run_summary(source_root: Path, base: dict, release: dict) -> dict:
    general = collect_plan(source_root, base, release, "general")
    extensions = collect_plan(source_root, base, release, "extensions")
    general_files = collect_files(source_root, general)
    extension_files = collect_files(source_root, extensions)
    overlap = sorted(set(general_files) & set(extension_files))
    allowed_shared_files = {
        "Assets/StellarFramework/KitCatalog/RepositoryReleaseCatalog.json",
    }
    unexpected_overlap = sorted(
        path for path in overlap
        if not path.endswith(".meta") and path not in allowed_shared_files
    )
    if unexpected_overlap:
        raise ReleaseError(f"General/Extensions source overlap is not allowed: {unexpected_overlap[:20]}")
    return {
        "generalProfiles": len(general.profile_ids),
        "extensionProfiles": len(extensions.profile_ids),
        "generalFiles": len(general_files),
        "extensionFiles": len(extension_files),
        "sharedMetadataFiles": sorted(set(overlap)),
        "requiredGeneralProfilesForExtensions": list(extensions.required_general_profiles),
        "domains": list(extensions.domains),
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-root", default=".")
    parser.add_argument("--general-target")
    parser.add_argument("--extensions-target")
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--validation", default="UNVERIFIED")
    args = parser.parse_args()

    source_root = Path(args.source_root).resolve()
    base = load_json(source_root / BASE_CATALOG)
    release = load_json(source_root / REPOSITORY_CATALOG)
    source_commit = run_git(source_root, "rev-parse", "HEAD")
    summary = dry_run_summary(source_root, base, release)

    if args.dry_run or (not args.general_target and not args.extensions_target):
        print(json.dumps({"sourceCommit": source_commit, **summary}, ensure_ascii=False, indent=2))
        return 0

    general_plan = collect_plan(source_root, base, release, "general")
    extension_plan = collect_plan(source_root, base, release, "extensions")

    if args.general_target:
        target = Path(args.general_target).resolve()
        verify_target_remote(target, general_plan.repository)
        require_committed_sources(source_root, release_inputs(source_root, general_plan, collect_files(source_root, general_plan)))
    if args.extensions_target:
        target = Path(args.extensions_target).resolve()
        verify_target_remote(target, extension_plan.repository)
        require_committed_sources(source_root, release_inputs(source_root, extension_plan, collect_files(source_root, extension_plan)))

    if args.general_target:
        target = Path(args.general_target).resolve()
        write_product_files(source_root, target, base, release, general_plan, source_commit, args.validation)
        verify_no_extension_assemblies_in_general(target, extension_plan.profile_ids, base)
    if args.extensions_target:
        target = Path(args.extensions_target).resolve()
        write_product_files(source_root, target, base, release, extension_plan, source_commit, args.validation)

    print(json.dumps({"sourceCommit": source_commit, **summary}, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except ReleaseError as exc:
        print(f"REPOSITORY RELEASE ERROR: {exc}", file=sys.stderr)
        raise SystemExit(2)
