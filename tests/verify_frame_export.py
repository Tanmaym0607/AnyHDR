"""Check the synthetic --export-test fixture using the independent OpenEXR reader."""
import json
import sys
from pathlib import Path
import OpenEXR
import numpy as np

folder = Path(sys.argv[1])
meta = json.loads((folder / "metadata.json").read_text())
with OpenEXR.File(str(folder / "source.exr")) as source, OpenEXR.File(str(folder / "processed.exr")) as converted:
    raw = source.channels()["RGB"].pixels
    hdr = converted.channels()["RGB"].pixels
    assert raw.shape == hdr.shape == (1, 8, 3)
    np.testing.assert_array_equal(raw[0, 3:6], np.eye(3, dtype=np.float16))
    np.testing.assert_array_equal(raw[0, -1], [2.5, 2.5, 2.5])
    np.testing.assert_allclose(hdr[0, -1].astype(float)*80, [370]*3, atol=.5)
    assert source.header()["whiteLuminance"] == 80
    assert sum(meta["HistogramCounts"]) == 8
    assert meta["InvalidPixels"] == 0 and meta["MaximumLuminanceNits"] == 370
print("OpenEXR independently decoded both files, verified RGB order, linear values, metadata and HDR white.")
