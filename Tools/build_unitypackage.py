"""Batch Package Importer のパッケージから、読み込むだけで使える .unitypackage を作る。

使い方: python Tools/UnityPackage/build_unitypackage.py [出力先.unitypackage]
  出力先を省略すると dist/BatchImporter_<version>.unitypackage

読み込むと Assets/MonakaLabo/BatchImporter/ に入る。
(.unitypackage では Packages/ の下に新しいパッケージを作れない。Packages/ 宛ての項目は、Unity が何も言わずに読み飛ばす)
.unitypackage は、GUID 毎のフォルダ(asset / asset.meta / pathname)を tar.gz にしたもの。
GUID は各ファイルの .meta から取るので、ALCOM 版と同じ GUID になる。
"""
import gzip
import io
import json
import re
import sys
import tarfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PKG = ROOT / "Packages" / "com.monakalabo.batch-importer"
UNITY_ROOT = "Assets/MonakaLabo/BatchImporter"
# 親フォルダ(.meta がリポジトリに無いので、ここで固定の GUID を決める。版が変わっても同じにする)
FOLDERS = [("Assets/MonakaLabo", "6d0b6a3c1f9e4b7d8a2c5e1f3b9d7a41"), ("Assets/MonakaLabo/BatchImporter", "1fc7f5a7c5384c11934d343e342717b4")]
FOLDER_META = (
    "fileFormatVersion: 2\n"
    "guid: {}\n"
    "folderAsset: yes\n"
    "DefaultImporter:\n"
    "  externalObjects: {{}}\n"
    "  userData: \n"
    "  assetBundleName: \n"
    "  assetBundleVariant: \n"
)
GUID = re.compile(r"^guid:\s*([0-9a-f]{32})\s*$", re.M)


def entries():
    """(GUID, Unity 内のパス, 実体のパス or None(フォルダ), .meta のパス)"""
    for meta in sorted(PKG.rglob("*.meta")):
        target = meta.with_suffix("")
        m = GUID.search(meta.read_text(encoding="utf-8"))
        if not m:
            raise SystemExit(f"GUID がありません: {meta}")
        if not target.exists():
            raise SystemExit(f".meta だけあって実体がありません: {meta}")
        rel = target.relative_to(PKG).as_posix()
        yield m.group(1), f"{UNITY_ROOT}/{rel}", (target if target.is_file() else None), meta
    # .meta が無いファイル(Unity が読まないので、入れない)
    for f in PKG.rglob("*"):
        if f.suffix != ".meta" and not Path(str(f) + ".meta").exists():
            print(f"注意: .meta が無いので入れません: {f.relative_to(PKG)}")


def add_dir(tar, guid):
    # Unity の .unitypackage は GUID 毎にフォルダの項目がある(無いと読み込まれない)
    info = tarfile.TarInfo(guid + "/")
    info.type = tarfile.DIRTYPE
    info.mode = 0o755
    info.mtime = int(time.time())
    tar.addfile(info)


def add(tar, name, data):
    info = tarfile.TarInfo(name)
    info.size = len(data)
    info.mtime = int(time.time())
    info.mode = 0o644
    tar.addfile(info, io.BytesIO(data))


def main():
    version = json.loads((PKG / "package.json").read_text(encoding="utf-8"))["version"]
    out = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "dist" / f"BatchImporter_{version}.unitypackage"
    out.parent.mkdir(parents=True, exist_ok=True)
    seen = set()
    count = 0
    # gzip のヘッダーの元のファイル名(FNAME)を "archtemp.tar" にする(Unity が書き出す物と同じ)。
    # tarfile の "w:gz" は出力名(xxx.unitypackage)を入れるが、そうすると Unity は「完了」を返すのに何も読み込まない。
    with open(out, "wb") as raw, gzip.GzipFile(filename="archtemp.tar", mode="wb", fileobj=raw) as gz,             tarfile.open(fileobj=gz, mode="w", format=tarfile.USTAR_FORMAT) as tar:
        for path, guid in FOLDERS:
            seen.add(guid)
            add_dir(tar, guid)
            add(tar, f"{guid}/pathname", path.encode("utf-8"))
            add(tar, f"{guid}/asset.meta", FOLDER_META.format(guid).encode("utf-8"))
        for guid, path, asset, meta in entries():
            if guid in seen:
                raise SystemExit(f"GUID が重複しています: {guid} ({path})")
            seen.add(guid)
            add_dir(tar, guid)
            if asset is not None:
                add(tar, f"{guid}/asset", asset.read_bytes())
            add(tar, f"{guid}/asset.meta", meta.read_bytes())
            add(tar, f"{guid}/pathname", path.encode("utf-8"))
            count += 1
    print(f"{out} ({count} 項目, version {version})")


if __name__ == "__main__":
    main()
