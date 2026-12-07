"""
Rewrites repo.json (the custom plugin repository) from FuriganaReader.csproj.
Run it after changing the version (or the description), before committing a release:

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
DOWNLOAD = f"https://github.com/{OWNER}/{NAME}/releases/latest/download/latest.zip"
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
        "DownloadLinkInstall": DOWNLOAD,
        "DownloadLinkUpdate": DOWNLOAD,
        "DownloadLinkTesting": DOWNLOAD,
        "IsHide": False,
        "IsTestingExclusive": False,
        "AcceptsFeedback": True,
        "LastUpdate": int(time.time()),
    }

    REPO.write_text(json.dumps([entry], ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"repo.json updated to {version}")


if __name__ == "__main__":
    main()
