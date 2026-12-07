"""
Rewrites repo.json (the custom plugin repository) from FuriganaReader.csproj.
Run it after changing the version (or the description), before committing a release. The
GitHub release must be tagged with the version (0.9.0.0 -> v0.9.0), because repo.json links to it:

    python Tools/update_repo.py

It copies the name, version, description, punchline and tags from the project file and sets
LastUpdate to now. Users who added the repository get the update once the new release's
latest.zip is uploaded on GitHub.
"""
import json
import pathlib
import re
import time

ROOT = pathlib.Path(__file__).resolve().parent.parent
CSPROJ = ROOT / "FuriganaReader" / "FuriganaReader.csproj"
REPO = ROOT / "repo.json"

OWNER = "KrissKar"
NAME = "FuriganaReader"
ICON = f"https://raw.githubusercontent.com/{OWNER}/{NAME}/master/{NAME}/images/icon.png"
API_LEVEL = 15  # Dalamud.NET.Sdk major version


def field(text, tag):
    match = re.search(f"<{tag}>(.*?)</{tag}>", text, re.S)
    if not match:
        raise SystemExit(f"{tag} not found in {CSPROJ.name}")
    return match.group(1).strip()


def main():
    csproj = CSPROJ.read_text(encoding="utf-8")
    version = field(csproj, "Version")

    # The release's own link, by its tag (0.9.0.0 -> v0.9.0). GitHub's "latest" link skips
    # pre-releases, so it cannot be used while the plugin is in beta.
    parts = version.split(".")
    tag = "v" + ".".join(parts[:3] if len(parts) > 3 and parts[3] == "0" else parts)
    download = f"https://github.com/{OWNER}/{NAME}/releases/download/{tag}/latest.zip"

    entry = {
        "Author": field(csproj, "Author"),
        "Name": field(csproj, "Name"),
        "InternalName": NAME,
        "AssemblyVersion": version,
        "TestingAssemblyVersion": version,
        "Description": field(csproj, "Description"),
        "Punchline": field(csproj, "Punchline"),
        "ApplicableVersion": "any",
        "RepoUrl": field(csproj, "RepoUrl"),
        "Tags": field(csproj, "Tags").split(";"),
        "DalamudApiLevel": API_LEVEL,
        "TestingDalamudApiLevel": API_LEVEL,
        "IconUrl": ICON,
        "DownloadLinkInstall": download,
        "DownloadLinkUpdate": download,
        "DownloadLinkTesting": download,
        "IsHide": False,
        "IsTestingExclusive": False,
        "AcceptsFeedback": True,
        "LastUpdate": int(time.time()),
    }

    REPO.write_text(json.dumps([entry], ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"repo.json updated to {version}; the GitHub release must be tagged {tag}")


if __name__ == "__main__":
    main()
