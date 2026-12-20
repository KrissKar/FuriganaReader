"""Reads and writes the plugin's data files: Brotli (.br, what the plugin ships) or gzip (.gz).

Brotli needs the brotli package: pip install brotli
"""
import contextlib
import gzip
import io


def _brotli():
    try:
        import brotli
        return brotli
    except ImportError:
        raise SystemExit('Writing .br files needs the brotli package: pip install brotli')


@contextlib.contextmanager
def write_text(path):
    """Opens a text file to write, compressed by its extension (.br or .gz), with \\n line ends."""
    if str(path).endswith('.br'):
        buffer = io.StringIO(newline='\n')
        yield buffer
        data = buffer.getvalue().encode('utf-8')
        with open(path, 'wb') as f:
            f.write(_brotli().compress(data, quality=11, lgwin=24))
    else:
        with gzip.open(path, 'wt', encoding='utf-8', compresslevel=9, newline='\n') as f:
            yield f


def read_lines(path):
    """The lines of a compressed text file (.br or .gz)."""
    if str(path).endswith('.br'):
        with open(path, 'rb') as f:
            text = _brotli().decompress(f.read()).decode('utf-8')
        return io.StringIO(text, newline='\n')
    return gzip.open(path, 'rt', encoding='utf-8')


def pack(source, target):
    """Brotli-compresses one file (used for the MeCab dictionary)."""
    with open(source, 'rb') as f:
        data = f.read()
    with open(target, 'wb') as f:
        f.write(_brotli().compress(data, quality=11, lgwin=24))
