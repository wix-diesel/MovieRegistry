"""実際に検証するツリーと直前のツリーから CI の対象を判定する。"""

import json
import os
import re
import subprocess
from pathlib import Path

IMAGES = {
    "catalog-api": ("src", "MovieRegistry.Catalog.API", ("src/MovieRegistry.ImageJobs/",)),
    "import-api": ("src", "MovieRegistry.Import.API", ("src/MovieRegister.Core/",)),
    "usermanager-api": ("src", "UserManager/UserManager.API", ()),
    "web": ("src/MovieRegistry.Web", "", ()),
}
API_DIRS = ("src/MovieCollector.Shared/", "src/MovieCollector.ServiceDefaults/")
API_FILES = {
    "src/.dockerignore",
    "src/Directory.Build.props",
    "src/Directory.Build.targets",
    "src/Directory.Packages.props",
    "src/global.json",
}
WEB_DIR = "src/MovieRegistry.Web/"
SQL_WORKFLOW = ".github/workflows/usermanager-db.yml"
USERMANAGER_API = "src/UserManager/UserManager.API/"
MIGRATION_SQL_FILES = {
    SQL_WORKFLOW,
    ".github/scripts/ci_changes.py",
    "global.json",
    "src/global.json",
    "src/Directory.Build.props",
    "src/Directory.Build.targets",
    "src/Directory.Packages.props",
    f"{USERMANAGER_API}UserManager.API.csproj",
    f"{USERMANAGER_API}Infrastructures/Repository/UserDbContext.cs",
    f"{USERMANAGER_API}Infrastructures/Repository/UserDbContextFactory.cs",
}
CONTAINER_CONFIG_FILES = {
    ".dockerignore", "Dockerfile", "Program.cs", "global.json",
    "index.html", "package.json", "pnpm-lock.yaml", "vite.config.ts",
    "deploymentConfig.ts", "deployment-config.js", "write-deployment-config.sh",
}
AUTH_CHANGED_LINES = (
    r"(^|[^[:alnum:]_])(Authorize(Attribute)?|AllowAnonymous(Attribute)?|"
    r"RequireAuthorization|UseAuthentication|UseAuthorization|AddAuthentication|AddAuthorization|"
    r"AuthenticationSchemes|AuthorizationPolicy|[[:alnum:]_]*Authorization[[:alnum:]_]*|"
    r"HasClaim|IsInRole|HumanReader|HumanCurrent|HumanPersonalWrite|HumanWriterCurrent|HumanAdminCurrent|"
    r"[[:alnum:]_]*(Firebase|EntraM2M|JwtBearer)[[:alnum:]_]*)([^[:alnum:]_]|$)"
)
NON_IMAGE_DIRS = (
    "src/MovieRegistry.ImageConversion.Worker/",
    "src/MovieRegistry.ImageProcessing/",
    "src/MovieRegistry.Web/e2e/",
    "src/MovieRegistry.Web/tests/",
)
NON_IMAGE_FILES = {
    "src/compose.local-firebase.yml",
    "src/dockerbuild_firebase.ps1",
    "src/MovieRegistry.Web/CHANGELOG.md",
    "src/MovieRegistry.Web/README.md",
    "src/MovieRegistry.Web/eslint.config.js",
    "src/MovieRegistry.Web/playwright.config.ts",
    "src/MovieRegistry.Web/vitest.config.ts",
    "src/MovieRegistry.Web/vitest.setup.ts",
}
ALL_FILES = {
    ".dockerignore",
    ".github/scripts/ci_changes.py",
    ".github/workflows/ci.yml",
    "global.json",
}
OTHER_DIRS = (
    "docs/",
    "specs/",
    "tools/",
    "src/ChromeExtension/",
    "src/IdentityMigration.CLI/",
    "src/MovieCollector.AppHost/",
    "src/MovieCollector.Tests/",
    "src/MovieRegister.CLI/",
    "src/MovieRegister.Tests/",
    "src/MovieSearcher/",
    "src/MovieSearcher.Tests/",
    "src/UserManager/UserManager.Tests/",
)
OTHER_FILES = {
    ".github/dependabot.yml",
    ".gitignore",
    "AGENTS.md",
    "CLAUDE.md",
    "DESIGN.md",
    "README.md",
}


def git(*args):
    return subprocess.check_output(("git", *args), stderr=subprocess.DEVNULL)


def comparison_base(event_name, event):
    if event_name == "pull_request":
        before = "HEAD^1"
        try:
            head = git("rev-parse", "--verify", "HEAD^2").decode().strip()
        except subprocess.CalledProcessError:
            return None
        if head != event.get("pull_request", {}).get("head", {}).get("sha"):
            return None
    elif event_name == "push" and not event.get("forced"):
        before = event.get("before") or ""
        if not re.fullmatch(r"[0-9a-f]{40}", before) or before == "0" * 40:
            return None
        try:
            git("cat-file", "-e", f"{before}^{{commit}}")
        except subprocess.CalledProcessError:
            try:
                git("fetch", "--no-tags", "--depth=1", "origin", before)
            except subprocess.CalledProcessError:
                return None
    else:
        return None
    return before


def changed_paths(before, *filters):
    try:
        diff = git("diff", "--no-ext-diff", "--no-renames", "--name-only", "-z", *filters, before, "HEAD", "--")
    except subprocess.CalledProcessError:
        return None
    return [os.fsdecode(path) for path in diff.split(b"\0") if path]


def is_source_input(path):
    return (
        path.startswith("src/")
        and not path.startswith("src/.github/")
        and Path(path).suffix.lower() not in {".md", ".mdx"}
        and Path(path).name != ".gitignore"
    )


def impact(paths):
    images = set()
    e2e = False
    ui = False
    for path in paths:
        if path in ALL_FILES or path.startswith(".github/scripts/"):
            return set(IMAGES), True, True
        if path in OTHER_FILES or path.startswith(OTHER_DIRS):
            continue
        if path in API_FILES or path.startswith(API_DIRS):
            images.update(name for name in IMAGES if name.endswith("-api"))
            e2e = True
            continue
        if path in {".github/workflows/e2e.yml", "src/MovieCollector.sln"} or path.startswith("src/MovieRegistry.E2EHost/"):
            e2e = True
            continue
        if path.startswith(NON_IMAGE_DIRS) or path in NON_IMAGE_FILES:
            # 4 つの配布イメージの入力に含まれない場合も、従来どおりアプリのテストを実行する。
            ui = True
            e2e = True
            continue
        for name, (context, project, extra_dirs) in IMAGES.items():
            folder = f"{context}/{project}" if project else context
            if path.startswith((folder + "/", *extra_dirs)):
                images.add(name)
                e2e = True
                break
        else:
            # 新しい入力を認識できないときは、検証と再ビルドを省略しない。
            return set(IMAGES), True, True
    return images, e2e, ui or "web" in images


def needs_container_validation(path):
    file = Path(path)
    return (
        path in ALL_FILES or path in API_FILES or path.startswith(".github/scripts/")
        or file.name in CONTAINER_CONFIG_FILES or file.suffix in {".csproj", ".esproj", ".props", ".targets"}
        or file.name.startswith(("appsettings.", "nginx", "tsconfig", "ApiStartup"))
        or any(part.lower() in {"auth", "authentication", "authorization", "firebase", "routing"} for part in file.parts)
        or re.search(r"Authorization|Authentication|Firebase|Invitation|CurrentUser|Login|HttpClient", file.name) is not None
    )


def main():
    event_name = os.environ["GITHUB_EVENT_NAME"]
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
    before = comparison_base(event_name, event)
    paths = changed_paths(before) if before is not None else None
    if paths is not None:
        paths = [path for path in paths if Path(path).suffix.lower() not in {".md", ".mdx"}]
    affected, e2e, ui = impact(paths) if paths is not None else (set(IMAGES), True, True)
    validate = set()
    if event_name == "pull_request":
        auth_paths = changed_paths(before, "-G", AUTH_CHANGED_LINES) if before is not None else None
        if paths is None or auth_paths is None:
            validate = set(IMAGES)
        else:
            candidates = [path for path in paths if needs_container_validation(path)]
            validate, _, _ = impact(candidates + auth_paths)
    matrix = [
        {
            "name": name,
            "context": context,
            "dockerfile": "/".join(filter(None, (context, project, "Dockerfile"))),
            "changed": name in affected,
        }
        for name, (context, project, _) in IMAGES.items()
    ]
    source_files = [path for path in (paths or []) if is_source_input(path)]
    dotnet = paths is None or any(
        not path.startswith(WEB_DIR) or Path(path).suffix in {".esproj", ".props", ".targets", ".csproj"}
        for path in source_files
    ) or any(path in ALL_FILES for path in (paths or []))
    broadcast = paths is None or any(path.startswith("tools/broadcast-schedule/") for path in (paths or []))
    migration_sql = paths is None or any(
        path in MIGRATION_SQL_FILES
        or path.startswith((f"{USERMANAGER_API}Infrastructures/Migrations/", f"{USERMANAGER_API}Domain/Entities/"))
        for path in (paths or [])
    )
    values = {
        "source": json.dumps(paths is None or bool(source_files)),
        "dotnet": json.dumps(dotnet),
        "broadcast": json.dumps(broadcast),
        "migration_sql": json.dumps(migration_sql),
        "validate": json.dumps([item for item in matrix if item["name"] in validate], separators=(",", ":")),
        "all": json.dumps(matrix, separators=(",", ":")),
        "ui": json.dumps(ui),
        "e2e": json.dumps(e2e),
    }
    print(f"対象イメージ: {', '.join(sorted(affected)) or 'なし'} / E2E: {e2e}")
    with Path(os.environ["GITHUB_OUTPUT"]).open("a") as output:
        output.writelines(f"{key}={value}\n" for key, value in values.items())


if __name__ == "__main__":
    main()
