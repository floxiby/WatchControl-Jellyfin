"""Generate the Jellyfin catalogue entry from the actual published archive."""
import datetime
import hashlib
import json
import sys
import zipfile
from pathlib import Path

archive = Path(sys.argv[1])
meta = json.loads(Path("meta.json").read_text(encoding="utf-8"))
repo = "https://github.com/floxiby/WatchControl-Jellyfin"
version = meta["version"]
tag = "v" + version.removesuffix(".0")
assert archive.name == "WatchControl-" + version.removesuffix(".0") + ".zip"
with zipfile.ZipFile(archive) as package:
    assert package.testzip() is None
    assert json.loads(package.read("meta.json")) == meta
    assert {"Jellyfin.Plugin.WatchControl.dll", "thumb.png"}.issubset(package.namelist())
    assert package.read("thumb.png") == Path("thumb.png").read_bytes()
path = Path("manifest.json")
existing = json.loads(path.read_text(encoding="utf-8"))
versions = next((p["versions"] for p in existing if p["guid"] == meta["guid"]), [])
published = next((v for v in versions if v["version"] == version), None)
checksum = hashlib.md5(archive.read_bytes()).hexdigest()
if published is not None and published["checksum"] != checksum:
    raise ValueError("A published version must never change its checksum")
entry = {
    "version": version,
    "changelog": meta["changelog"],
    "targetAbi": meta["targetAbi"],
    "sourceUrl": f"{repo}/releases/download/{tag}/{archive.name}",
    "checksum": checksum,
    "timestamp": published["timestamp"] if published else datetime.datetime.now(datetime.timezone.utc).isoformat(),
}
manifest = {
    k: meta[k] for k in ("guid", "name", "overview", "description", "owner", "category")
}
manifest["imageUrl"] = "https://raw.githubusercontent.com/floxiby/WatchControl-Jellyfin/main/thumb.png"
manifest["versions"] = [entry] + [v for v in versions if v["version"] != version]
path.write_text(json.dumps([manifest], ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
