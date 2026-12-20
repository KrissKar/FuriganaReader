"""Packs data files for the plugin as Brotli (.br).

  python pack_data.py ipadic DIR
      Packs the MeCab IPADIC dictionary from DIR (the package's content/IpaDic folder, e.g.
      %USERPROFILE%/.nuget/packages/libnmecab.ipadicbin/0.10.0/content/IpaDic) into
      FuriganaReader/Data/IpaDic. Only needed when the LibNMeCab.IpaDicBin version changes.

  python pack_data.py convert FILE.gz [...]
      Rewrites .gz data files as .br next to them.

Needs: pip install brotli
"""
import os
import shutil
import sys

from datafile import pack, read_lines, write_text

DATA = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'FuriganaReader', 'Data')
DICTIONARY_FILES = ['char.bin', 'matrix.bin', 'sys.dic', 'unk.dic']
LICENCE_FILES = ['COPYING', 'AUTHORS']


def pack_ipadic(source):
    target = os.path.join(DATA, 'IpaDic')
    os.makedirs(target, exist_ok=True)
    for name in DICTIONARY_FILES:
        pack(os.path.join(source, name), os.path.join(target, name + '.br'))
        print('packed', name)
    for name in LICENCE_FILES:
        shutil.copyfile(os.path.join(source, name), os.path.join(target, name))


def convert(path):
    out = path[:-3] + '.br'
    with write_text(out) as f:
        for line in read_lines(path):
            f.write(line)
    print('wrote', out)


if __name__ == '__main__':
    if len(sys.argv) == 3 and sys.argv[1] == 'ipadic':
        pack_ipadic(sys.argv[2])
    elif len(sys.argv) >= 3 and sys.argv[1] == 'convert':
        for p in sys.argv[2:]:
            convert(p)
    else:
        print(__doc__)
