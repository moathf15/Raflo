"""Builds Riflo/Resources/i18n/{ar,en,ur,id}.json from the tables. Run: python3 tools/i18n/build.py"""
import json, os, sys
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
from texts_a import T as A
from texts_b import T as B
from texts_c import T as C
from texts_d import T as D
from texts_e import T as E
from texts_f import T as F
from texts_g import T as G
all_ = {}
for part in (A, B, C, D, E, F, G):
    for k, v in part.items():
        assert k not in all_, f"duplicate {k}"
        assert len(v) == 4 and all(isinstance(x, str) and x for x in v), k
        all_[k] = v
out = os.path.join(here, "..", "..", "Riflo", "Resources", "i18n")
os.makedirs(out, exist_ok=True)
for i, lang in enumerate(["ar", "en", "ur", "id"]):
    with open(os.path.join(out, f"{lang}.json"), "w", encoding="utf-8") as f:
        json.dump({k: v[i] for k, v in sorted(all_.items())}, f, ensure_ascii=False, indent=1)
print(len(all_), "keys")
