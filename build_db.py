# -*- coding: utf-8 -*-
"""
Build wenyan.db — Unified Offline Classical Chinese Original-Meaning vs Modern-Distortion SQLite DB.

Integrates 7 pure-text authoritative sources:
1. Glyph Formation & Etymology (MakeMeAHanzi + Shuowen Jiezi & Duan Yucai's Commentary 说文解字段注)
2. Wang Li Ancient Chinese Dictionary (王力古汉语字典文字版 12,392 + 古汉语常用字字典王力版 14,153)
3. Ciyuan 3rd Edition (辞源第三版文字版 163,493 entries — strictly pre-1840 classical senses)
4. Hanyu Da Cidian 2.0 (汉语大词典 362,461 entries — chronological historical citations)
5. BNU Tongjiazi Knowledge Base (北师大古汉语通假字知识库 8,350 pairs + 11,000 citations) & ancient_chinese.json
6. Excavated Classics (马王堆帛书 & 郭店楚简《老子》对照 + 王弼古注、《庄子》、《四书》、《传习录》、《金刚经》)
7. Modern Chinese Contrast Target (chinese-xinhua word/ci/idiom modern mainstream definitions)
"""

import gzip
import html
import json
import os
import re
import sqlite3
import struct
import sys
import types
import urllib.request
import zipfile
from collections import defaultdict

# Mock unused C-lzo so readmdict loads cleanly for zlib-compressed MDX v2 dictionaries
sys.modules["lzo"] = types.ModuleType("lzo")
from readmdict import MDX  # noqa: E402
from opencc import OpenCC  # noqa: E402
import pyzipper  # noqa: E402

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
SRC_DIR = os.path.join(BASE_DIR, "sources")
DB_PATH = os.path.join(BASE_DIR, "wenyan.db")

_RAW_T2S = OpenCC("t2s")
_RAW_S2T = OpenCC("s2t")

# Precompute C-speed str.translate tables across Basic + Ext-A CJK blocks (100x faster than per-word OpenCC!)
_ALL_CJK = "".join(chr(c) for c in range(0x3400, 0xA000))
_T2S_TRANS = str.maketrans(_ALL_CJK, "".join(_RAW_T2S.convert(ch)[0] for ch in _ALL_CJK))
_S2T_TRANS = str.maketrans(_ALL_CJK, "".join(_RAW_S2T.convert(ch)[0] for ch in _ALL_CJK))


class FastCC:
    def __init__(self, table):
        self._t = table

    def convert(self, s: str) -> str:
        return s.translate(self._t) if s else ""


CC_T2S = FastCC(_T2S_TRANS)
CC_S2T = FastCC(_S2T_TRANS)

SOURCE_MANIFEST = [
    ("makemeahanzi_dict.txt", "https://raw.githubusercontent.com/skishore/makemeahanzi/master/dictionary.txt", 2_000_000),
    ("tongjiazi_kb.zip", "https://raw.githubusercontent.com/frederick-wang/tongjiazi-resources/main/knowledge_base/tongjiazi_knowledge_base.zip", 900_000),
    ("ancient_chinese.json", "https://raw.githubusercontent.com/lwl5219/ancient_chinese/master/dict/out_file/ancient_chinese.json", 2_000_000),
    ("shuowen_duanzhu.mdx", "https://downloads.freemdict.com/100G_Super_Big_Collection/%E6%B1%89%E8%AF%AD/%E5%AD%97%E5%85%B8/%5B%E6%B1%89-%E6%B1%89%5D%20%E6%96%B0%E5%88%B6%E4%BD%9C%E3%80%8A%E8%AF%B4%E6%96%87%E8%A7%A3%E5%AD%97%E6%AE%B5%E6%B3%A8%E3%80%8B/%5B%E6%B1%89-%E6%B1%89%5D%20%E6%96%B0%E5%88%B6%E4%BD%9C%E3%80%8A%E8%AF%B4%E6%96%87%E8%A7%A3%E5%AD%97%E6%AE%B5%E6%B3%A8%E3%80%8B.mdx", 2_000_000),
    ("wangli_zidian.mdx", "https://downloads.freemdict.com/Recommend/%E7%8E%8B%E5%8A%9B%E5%8F%A4%E6%B1%89%E8%AF%AD%E5%AD%97%E5%85%B8%E6%96%87%E5%AD%97%E7%89%88/9%E6%9C%8818%E6%97%A5/%E7%8E%8B%E5%8A%9B%E5%8F%A4%E6%B1%89%E8%AF%AD%E5%AD%97%E5%85%B8%E6%96%87%E5%AD%97%E7%89%88.mdx", 4_000_000),
    ("wangli_changyong.mdx", "https://downloads.freemdict.com/%E5%B0%9A%E6%9C%AA%E6%95%B4%E7%90%86/06mdict/%E5%8F%A4%E6%BC%A2%E8%AA%9E%E5%B8%B8%E7%94%A8%E5%AD%97%E5%AD%97%E5%85%B84%EF%BC%88%E7%8E%8B%E5%8A%9B%E7%89%88%EF%BC%892019-10-1/%E5%8F%A4%E6%BC%A2%E8%AA%9E%E5%B8%B8%E7%94%A8%E5%AD%97%E5%AD%97%E5%85%B84%EF%BC%88%E7%8E%8B%E5%8A%9B%E7%89%88%EF%BC%892019-10-1.mdx", 2_500_000),
    ("ciyuan3.mdx", "https://downloads.freemdict.com/Recommend/%E8%BE%9E%E6%BA%90%EF%BC%88%E7%AC%AC%E4%B8%89%E7%89%88%EF%BC%89/%E6%B5%8B%E8%AF%95/%E8%BE%9E%E6%BA%903(%E6%B5%8B%E8%AF%95%E7%89%88).mdx", 18_000_000),
    ("hanyudacidian-2.0-stardict.zip", "https://github.com/scillidan/share_hanyudacidian/releases/download/2.0/hanyudacidian-2.0-stardict.zip", 60_000_000),
    ("xinhua_word.json", "https://raw.githubusercontent.com/pwxcoo/chinese-xinhua/master/data/word.json", 20_000_000),
    ("xinhua_idiom.json", "https://raw.githubusercontent.com/pwxcoo/chinese-xinhua/master/data/idiom.json", 8_000_000),
    ("xinhua_ci.json", "https://raw.githubusercontent.com/pwxcoo/chinese-xinhua/master/data/ci.json", 15_000_000),
    ("classics/daodejing.json", "https://raw.githubusercontent.com/leoxmrsh007/daodejing/main/data/daodejing.json", 1_500_000),
    ("classics/zhuangzi.json", "https://raw.githubusercontent.com/leoxmrsh007/daodejing/main/data/zhuangzi/chapters.json", 500_000),
    ("classics/sishu.json", "https://raw.githubusercontent.com/leoxmrsh007/daodejing/main/data/ss/chapters.json", 5_000),
    ("classics/chuanxilu.json", "https://raw.githubusercontent.com/leoxmrsh007/daodejing/main/data/cxl/chapters.json", 5_000),
    ("classics/jingangjing.json", "https://raw.githubusercontent.com/leoxmrsh007/daodejing/main/data/jgj/chapters.json", 20_000),
]


def download_resumable(url: str, dst: str, min_bytes: int):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    if os.path.exists(dst) and os.path.getsize(dst) >= min_bytes:
        return
    print(f"Fetching {os.path.basename(dst)} ...")
    chunk = 4 * 1024 * 1024
    total = 0
    try:
        hreq = urllib.request.Request(url, method="HEAD", headers={"User-Agent": "Mozilla/5.0"})
        with urllib.request.urlopen(hreq, timeout=20) as hr:
            total = int(hr.headers.get("Content-Length") or "0")
            accept_ranges = "bytes" in (hr.headers.get("Accept-Ranges") or "").lower()
    except Exception:
        total = 0
        accept_ranges = False

    if total > chunk and accept_ranges:
        cur = os.path.getsize(dst) if os.path.exists(dst) else 0
        with open(dst, "ab" if cur > 0 else "wb") as out:
            while cur < total:
                end = min(total - 1, cur + chunk - 1)
                rreq = urllib.request.Request(
                    url, headers={"User-Agent": "Mozilla/5.0", "Range": f"bytes={cur}-{end}"}
                )
                with urllib.request.urlopen(rreq, timeout=60) as resp:
                    buf = resp.read()
                    if not buf:
                        break
                    out.write(buf)
                    cur += len(buf)
        return

    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
    with urllib.request.urlopen(req, timeout=180) as r, open(dst, "wb") as out:
        while True:
            buf = r.read(512 * 1024)
            if not buf:
                break
            out.write(buf)


def ensure_all_sources():
    os.makedirs(os.path.join(SRC_DIR, "classics"), exist_ok=True)
    for rel_path, url, min_sz in SOURCE_MANIFEST:
        dst = os.path.join(SRC_DIR, rel_path.replace("/", os.sep))
        try:
            download_resumable(url, dst, min_sz)
        except Exception as e:
            print(f"Warning: could not fetch {rel_path} ({e}); continuing with available sources.")


TAG_RE = re.compile(r"<[^>]+>")
WS_RE = re.compile(r"[ \t\u00a0\u3000]+")
CJK_ONLY_RE = re.compile(r"[^\u4e00-\u9fff\u3400-\u4dbf]")


def strip_html(s: str) -> str:
    if not s:
        return ""
    s = re.sub(r"<br\s*/?>", "\n", s, flags=re.I)
    s = TAG_RE.sub("", s)
    s = html.unescape(s)
    s = WS_RE.sub(" ", s)
    return s.strip()


def norm_cjk(s: str) -> str:
    return CJK_ONLY_RE.sub("", s or "")


def parse_makemeahanzi():
    """Extract structural formation & decomposition hints."""
    path = os.path.join(SRC_DIR, "makemeahanzi_dict.txt")
    res = {}
    if not os.path.exists(path):
        return res
    type_map = {
        "pictographic": "象形",
        "ideographic": "指事/会意",
        "pictophonetic": "形声",
    }
    with open(path, "r", encoding="utf-8", errors="ignore") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            d = json.loads(line)
            ch = d.get("character", "").strip()
            if not ch:
                continue
            decomp = d.get("decomposition", "")
            et = d.get("etymology") or {}
            etype = type_map.get(et.get("type", ""), "")
            parts = []
            if etype:
                parts.append(etype)
            if decomp and decomp != "？":
                parts.append(f"构形[{decomp}]")
            if et.get("semantic") and et.get("phonetic"):
                parts.append(f"从{et['semantic']}，{et['phonetic']}声")
            elif et.get("phonetic"):
                parts.append(f"{et['phonetic']}声")
            if parts:
                res[ch] = " · ".join(parts)
    print(f"[1/7] MakeMeAHanzi glyph structures: {len(res)}")
    return res


def parse_shuowen_duanzhu():
    """
    Parse 说文解字段注 MDX.
    Blue text = 许慎《说文解字》原文; Black text = 段玉裁《说文解字注》考证.
    """
    path = os.path.join(SRC_DIR, "shuowen_duanzhu.mdx")
    res = {}
    if not os.path.exists(path):
        return res
    mdx = MDX(path)
    for k_b, v_b in mdx.items():
        k = k_b.decode("utf-8", errors="ignore").strip()
        if not k or len(k) > 2 or k.startswith("00"):
            continue
        raw = v_b.decode("utf-8", errors="ignore")
        # Extract blue block
        m_blue = re.search(r'<font color="blue"[^>]*>(.*?)</font>\s*(?:<p|$)', raw, flags=re.S | re.I)
        if not m_blue:
            m_blue = re.search(r'<font color="blue"[^>]*>(.*)', raw, flags=re.S | re.I)
        if not m_blue:
            continue
        body = m_blue.group(1)
        # Extract Duan Yucai notes inside <font color="black">...</font>
        duan_notes = [strip_html(x) for x in re.findall(r'<font color="black"[^>]*>(.*?)</font>', body, flags=re.S | re.I)]
        # Remove black notes to get pure Xu Shen Shuowen text!
        shuowen_only = re.sub(r'<font color="black"[^>]*>.*?</font>', "", body, flags=re.S | re.I)
        shuowen_txt = strip_html(shuowen_only).replace("\n", " ").strip()
        shuowen_txt = re.sub(r"\s+", "", shuowen_txt)
        if not shuowen_txt:
            continue

        # Pick the most informative Duan Yucai clarification (strip phonetic fanqie tail)
        duan_clean = ""
        for dn in duan_notes:
            dn = re.sub(r"[。，、]?\s*[^\s。，]{1,3}切[。，]?\s*(?:古音在)?(?:[一二三四五六七八九十]+部)?[。.]?$", "", dn).strip()
            if len(dn) >= 6 and not re.match(r"^[一二三四五六七八九十]+部[。.]?$", dn):
                duan_clean = dn
                break
        if len(duan_clean) > 95:
            duan_clean = duan_clean[:93].rstrip("，、 ") + "…"
        if len(shuowen_txt) > 75:
            shuowen_txt = shuowen_txt[:73] + "…"

        entry_str = f"《说文》：“{shuowen_txt}”"
        if duan_clean:
            entry_str += f" 段玉裁注：{duan_clean}"
        res[k] = entry_str
    print(f"[2/7] Shuowen Jiezi & Duan Yucai Commentary: {len(res)}")
    return res


def parse_wangli():
    """
    Parse 王力古汉语字典文字版 (12,392) & 古汉语常用字字典王力版 (14,153).
    Extracts: pinyin + rhyme group, top 3 original ancient senses + earliest citation, and [辨]/[注意] warnings.
    """
    p1 = os.path.join(SRC_DIR, "wangli_zidian.mdx")
    p2 = os.path.join(SRC_DIR, "wangli_changyong.mdx")
    pinyin_map = {}
    senses_map = {}
    warn_map = {}

    if os.path.exists(p1):
        mdx = MDX(p1)
        for k_b, v_b in mdx.items():
            k = k_b.decode("utf-8", errors="ignore").strip()
            if not k or len(k) > 2 or "@@@LINK=" in v_b.decode("utf-8", errors="ignore")[:40]:
                continue
            raw = v_b.decode("utf-8", errors="ignore")
            # Pinyin & Old Chinese rhyme group
            m_py = re.search(r'<span class="pinyin">(.*?)</span>([^<]{0,30})', raw)
            if m_py and k not in pinyin_map:
                py = strip_html(m_py.group(1))
                extra = strip_html(m_py.group(2)).strip(" ，。1234.")
                # Keep concise fanqie + bu
                m_bu = re.search(r"([^\s，。]+切).*?([^\s，。]+部)", extra)
                if m_bu:
                    pinyin_map[k] = f"{py} · {m_bu.group(1)}({m_bu.group(2)})"
                elif py:
                    pinyin_map[k] = py

            # Extract numbered senses <span class="xuhao">❶</span><span class="shiyi">...</span><span class="shuzheng">...</span>
            sense_items = []
            for m_s in re.finditer(
                r'<span class="xuhao">(.*?)</span>\s*<span class="shiyi">(.*?)</span>(.*?)(?=<span class="xuhao">|</div>|<p class="bian"|$)',
                raw,
                flags=re.S,
            ):
                xh = strip_html(m_s.group(1))
                sy = strip_html(m_s.group(2)).strip()
                rest = m_s.group(3)
                # First shuzheng citation
                m_sz = re.search(r'<span class="shuzheng">(.*?)</span>', rest, flags=re.S)
                cite = ""
                if m_sz:
                    c_txt = strip_html(m_sz.group(1)).replace("\n", "")
                    # Keep just the first classic quote
                    parts = c_txt.split("。")
                    if parts and parts[0]:
                        cite = parts[0][:46] + ("…" if len(parts[0]) > 46 else "。")
                item = f"{xh} {sy}" + (f"（{cite}）" if cite else "")
                sense_items.append(item)
                if len(sense_items) >= 3:
                    break
            if sense_items and k not in senses_map:
                senses_map[k] = "《王力》" + " ".join(sense_items)

            # Check for [辨] / [注意] / 今义 warnings
            for m_w in re.finditer(r"(?:【辨】|【注意】|［辨］|［注意］|按：|注意：)(.*?)(?:</p>|</div>)", raw, flags=re.S):
                wt = strip_html(m_w.group(1)).replace("\n", " ")
                if wt and k not in warn_map:
                    warn_map[k] = wt[:110] + ("…" if len(wt) > 110 else "")

    if os.path.exists(p2):
        mdx2 = MDX(p2)
        for k_b, v_b in mdx2.items():
            k = k_b.decode("utf-8", errors="ignore").strip()
            if not k or len(k) > 4:
                continue
            raw = v_b.decode("utf-8", errors="ignore")
            if raw.startswith("@@@LINK="):
                continue
            if k not in pinyin_map:
                m_hw = re.search(r"<x-hw>(.*?)</x-hw>", raw)
                if m_hw:
                    parts = strip_html(m_hw.group(1)).split()
                    if len(parts) >= 2:
                        pinyin_map[k] = parts[1]
            # Check for [注意] or [辨] in 常用字字典 (very rich in ancient vs modern warnings!)
            m_note = re.search(r"(?:【注意】|【辨】|\[注意\]|\[辨\])(.*?)(?:</main>|$)", raw, flags=re.S)
            if m_note and k not in warn_map:
                wt = strip_html(m_note.group(1)).replace("\n", " ").replace("～", k)
                if wt:
                    warn_map[k] = wt[:115] + ("…" if len(wt) > 115 else "")
            if k not in senses_map:
                items = []
                for m_dt in re.finditer(r"<x-n>(.*?)</x-n>(.*?)(?=<x-n>|【注意】|【辨】|$)", raw, flags=re.S):
                    xn = strip_html(m_dt.group(1))
                    chunk = strip_html(m_dt.group(2)).replace("\n", " ").replace("～", k)
                    chunk = WS_RE.sub(" ", chunk).strip()
                    if chunk:
                        items.append(f"{xn} {chunk[:58]}" + ("…" if len(chunk) > 58 else ""))
                    if len(items) >= 3:
                        break
                if items:
                    senses_map[k] = "《王力常用》" + " ".join(items)

    print(f"[3/7] Wang Li Dictionaries: senses={len(senses_map)}, warnings={len(warn_map)}")
    return pinyin_map, senses_map, warn_map


def parse_ciyuan3():
    """
    Parse 辞源第三版 (163,493 pre-1840 classical entries).
    """
    path = os.path.join(SRC_DIR, "ciyuan3.mdx")
    res = {}
    py_map = {}
    if not os.path.exists(path):
        return py_map, res
    mdx = MDX(path)
    for k_b, v_b in mdx.items():
        k = k_b.decode("utf-8", errors="ignore").strip()
        if not k or len(k) > 8:
            continue
        raw = v_b.decode("utf-8", errors="ignore")
        if raw.startswith("@@@LINK="):
            continue
        # Extract numbered senses <zyi><xuhao>㊀</xuhao><shiyi1>...</shiyi1>...</zyi>
        senses = []
        for m in re.finditer(r"<zyi>\s*(?:<xuhao>(.*?)</xuhao>)?\s*<shiyi1>(.*?)</shiyi1>(.*?)</zyi>", raw, flags=re.S):
            xh = strip_html(m.group(1)) or "❶"
            sy = strip_html(m.group(2))
            cite = strip_html(m.group(3)).strip(" 。，")
            if cite:
                first_sent = cite.split("。")[0]
                cite_short = first_sent[:52] + ("…" if len(first_sent) > 52 else "")
                senses.append(f"{xh} {sy}（{cite_short}）")
            else:
                senses.append(f"{xh} {sy}")
            if len(senses) >= 2:
                break
        if not senses:
            # Single-definition entry without <shiyi1>
            zyis = re.findall(r"<zyi>(.*?)</zyi>", raw, flags=re.S)
            for z in zyis:
                zt = strip_html(z)
                if not zt or re.match(r"^\d+画\s", zt) or "切，" in zt[:25]:
                    continue
                senses.append(zt[:110] + ("…" if len(zt) > 110 else ""))
                if len(senses) >= 2:
                    break
        if senses and k not in res:
            res[k] = "《辞源》" + " ".join(senses)
    print(f"[4/7] Ciyuan 3rd Edition (pre-1840): {len(res)}")
    return py_map, res


def parse_hanyudacidian():
    """
    Parse 汉语大词典 2.0 StarDict (362,461 entries).
    Extracts earliest sense (<small>1.</small>) and late evolution sense if multi-sense.
    """
    path = os.path.join(SRC_DIR, "hanyudacidian-2.0-stardict.zip")
    early_map = {}
    late_map = {}
    if not os.path.exists(path):
        return early_map, late_map

    with zipfile.ZipFile(path) as zf:
        idx_name = [n for n in zf.namelist() if n.endswith(".idx") or n.endswith(".idx.gz")][0]
        dz_name = [n for n in zf.namelist() if n.endswith(".dict.dz") or n.endswith(".dict")][0]
        idx_bytes = zf.read(idx_name)
        if idx_name.endswith(".gz"):
            idx_bytes = gzip.decompress(idx_bytes)
        dz_bytes = zf.read(dz_name)
        if dz_name.endswith(".dz"):
            dz_bytes = gzip.decompress(dz_bytes)

    p = 0
    n_idx = len(idx_bytes)
    small_split = re.compile(r"<small>\d+\.</small>")
    while p < n_idx:
        nul = idx_bytes.find(b"\x00", p)
        if nul < 0:
            break
        w = idx_bytes[p:nul].decode("utf-8", errors="ignore").strip()
        off, sz = struct.unpack(">II", idx_bytes[nul + 1 : nul + 9])
        p = nul + 9
        if not w or len(w) > 8 or w in early_map:
            continue
        raw = dz_bytes[off : off + sz].decode("utf-8", errors="ignore")
        parts = small_split.split(raw)
        if len(parts) >= 2:
            s1 = strip_html(parts[1]).replace("\n", " ").strip()
            if s1:
                early_map[w] = "《汉大初义》" + (s1[:105] + "…" if len(s1) > 105 else s1)
            if len(parts) >= 3:
                slast = strip_html(parts[-1]).replace("\n", " ").strip()
                if slast and ("后多指" in slast or "今" in slast or "近代" in slast or "清" in slast or "比喻" in slast):
                    late_map[w] = slast[:90] + ("…" if len(slast) > 90 else "")
        else:
            s0 = strip_html(raw).replace("\n", " ").strip()
            if s0:
                early_map[w] = "《汉大》" + (s0[:105] + "…" if len(s0) > 105 else s0)
                if "后多指" in s0:
                    idx_h = s0.find("后多指")
                    late_map[w] = s0[idx_h : idx_h + 85]

    print(f"[5/7] Hanyu Da Cidian 2.0: early={len(early_map)}, late_evolution={len(late_map)}")
    return early_map, late_map


def parse_tongjia_and_wyw():
    """
    Parse BNU Tongjiazi Knowledge Base (8,350 pairs) + ancient_chinese.json (3,915 entries).
    """
    tj_map = defaultdict(list)
    path_tj = os.path.join(SRC_DIR, "tongjiazi_kb.zip")
    if os.path.exists(path_tj):
        with pyzipper.AESZipFile(path_tj) as zf:
            zf.setpassword(b"BEIJING_NORMAL_UNIVERSITY")
            yuliao = {}
            for line in zf.read("yuliao.jsonl").decode("utf-8", errors="ignore").splitlines():
                if not line.strip():
                    continue
                d = json.loads(line)
                yuliao[d["语料ID"]] = f"{d.get('出处','')}“{d.get('语料','')[:24]}”"
            for line in zf.read("tongjia_links.jsonl").decode("utf-8", errors="ignore").splitlines():
                if not line.strip():
                    continue
                d = json.loads(line)
                tj = d.get("通假字", "").strip()
                zz = d.get("正字", "").strip()
                sy = re.sub(r"通“\s*[^”]+\s*”[。，]?", "", d.get("释义", "")).strip()
                yids = d.get("关联语料ID集合") or []
                cite = yuliao.get(yids[0], "") if yids else ""
                if tj and zz and len(tj_map[tj]) < 3:
                    item = f"通「{zz}」({sy[:22]})" + (f" {cite}" if cite else "")
                    tj_map[tj].append(item.strip())

    wyw_map = {}
    path_ac = os.path.join(SRC_DIR, "ancient_chinese.json")
    if os.path.exists(path_ac):
        ac = json.load(open(path_ac, "r", encoding="utf-8"))
        for row in ac:
            w = (row.get("word") or "").strip()
            exp = row.get("explain") or {}
            if not w or not isinstance(exp, dict):
                continue
            chunks = []
            for py, defs in exp.items():
                clean_defs = [strip_html(x) for x in defs[:2]]
                chunks.append(f"[{py}] " + " ".join(clean_defs))
                if len(chunks) >= 2:
                    break
            if chunks:
                s = " ".join(chunks)
                wyw_map[w] = s[:120] + ("…" if len(s) > 120 else "")

    tj_final = {k: "；".join(v) for k, v in tj_map.items()}
    print(f"[6/7] Tongjiazi: {len(tj_final)} chars, AncientChinese JSON: {len(wyw_map)}")
    return tj_final, wyw_map


def load_json_array_resilient(path: str):
    if not os.path.exists(path) or os.path.getsize(path) < 100:
        return []
    raw = open(path, "r", encoding="utf-8", errors="ignore").read().strip()
    try:
        return json.loads(raw)
    except Exception:
        out = []
        for m in re.finditer(r"\{[^{}]+\}", raw):
            try:
                out.append(json.loads(m.group(0)))
            except Exception:
                pass
        return out


def parse_modern_xinhua():
    """
    Parse chinese-xinhua (word.json, ci.json, idiom.json) as modern mainstream contrast target.
    """
    mod_map = {}
    mod_py = {}

    w_path = os.path.join(SRC_DIR, "xinhua_word.json")
    for row in load_json_array_resilient(w_path):
        w = (row.get("word") or "").strip()
        exp = (row.get("explanation") or "").replace("\n", " ").strip()
        py = (row.get("pinyin") or "").strip()
        if w and exp:
            exp = WS_RE.sub(" ", exp)
            mod_map[w] = exp[:95] + ("…" if len(exp) > 95 else "")
            if py:
                mod_py[w] = py

    id_path = os.path.join(SRC_DIR, "xinhua_idiom.json")
    for row in load_json_array_resilient(id_path):
        w = (row.get("word") or "").strip()
        exp = (row.get("explanation") or "").replace("\n", " ").strip()
        py = (row.get("pinyin") or "").strip()
        if w and exp:
            mod_map[w] = exp[:95] + ("…" if len(exp) > 95 else "")
            if py and w not in mod_py:
                mod_py[w] = py

    ci_path = os.path.join(SRC_DIR, "xinhua_ci.json")
    for row in load_json_array_resilient(ci_path):
        w = (row.get("ci") or "").strip()
        exp = (row.get("explanation") or "").replace("\n", " ").strip()
        if w and exp and w not in mod_map:
            exp = WS_RE.sub(" ", exp)
            mod_map[w] = exp[:95] + ("…" if len(exp) > 95 else "")

    print(f"[7/7] Modern Contrast Target (Xinhua word/ci/idiom): {len(mod_map)}")
    return mod_py, mod_map


def build_classics_and_curated(cur):
    """
    Populate `classics` table (with excavated Guodian Bamboo / Mawangdui Silk diffs!)
    and `sentence_cache` table with high-precision curated distortion-busting entries.
    """
    c_dir = os.path.join(SRC_DIR, "classics")
    classic_rows = []

    # 1. Daodejing with Mawangdui Silk & Guodian Bamboo diffs!
    ddj_path = os.path.join(c_dir, "daodejing.json")
    if os.path.exists(ddj_path):
        ddj = json.load(open(ddj_path, "r", encoding="utf-8"))
        for ch in ddj.get("chapters", []):
            cnum = ch.get("chapter")
            orig = ch.get("original", "")
            silk_t = (ch.get("postsilk_text") or "").strip()
            silk_d = (ch.get("postsilk_diff") or "").strip()
            gd_t = (ch.get("guodian_text") or "").strip()
            gd_d = (ch.get("guodian_diff") or "").strip()
            wb = (ch.get("wangbi_note") or "").strip()

            exc_parts = []
            if gd_d:
                exc_parts.append(f"战国郭店楚简：{gd_d[:65]}")
            elif gd_t:
                exc_parts.append(f"战国郭店楚简存本：{gd_t[:55]}")
            if silk_d:
                exc_parts.append(f"西汉马王堆帛书：{silk_d[:75]}")
            elif silk_t:
                exc_parts.append(f"西汉马王堆帛书：{silk_t[:60]}")
            exc_note = "；".join(exc_parts)
            wb_short = wb[:120] + ("…" if len(wb) > 120 else "")

            # Split chapter into clauses and full sentences
            for sent in re.split(r"[。！？；\n]", orig):
                sent = sent.strip()
                if not sent:
                    continue
                clauses = [sent] + [c.strip() for c in sent.split("，") if len(norm_cjk(c)) >= 4]
                for cl in clauses:
                    nk = norm_cjk(cl)
                    if 4 <= len(nk) <= 32:
                        title = f"《老子》第{cnum}章"
                        classic_rows.append((nk, cl, title, exc_note, f"魏晋王弼原注：{wb_short}" if wb_short else ""))
                        nk_t = norm_cjk(CC_S2T.convert(cl))
                        if nk_t != nk:
                            classic_rows.append((nk_t, cl, title, exc_note, f"魏晋王弼原注：{wb_short}" if wb_short else ""))

    # 2. Other classics (Zhuangzi, Sishu, Chuanxilu, Jingangjing)
    other_books = [
        ("zhuangzi.json", "《庄子》"),
        ("sishu.json", "《四书》"),
        ("chuanxilu.json", "《传习录》"),
        ("jingangjing.json", "《金刚经》"),
    ]
    for fn, bname in other_books:
        fp = os.path.join(c_dir, fn)
        if not os.path.exists(fp):
            continue
        data = json.load(open(fp, "r", encoding="utf-8"))
        ch_list = data.get("chapters", data) if isinstance(data, dict) else data
        if not isinstance(ch_list, list):
            continue
        for ch in ch_list:
            if not isinstance(ch, dict):
                continue
            ctitle = ch.get("title") or ch.get("name") or ""
            full_title = f"{bname}·{ctitle}" if ctitle else bname
            # Extract text paragraphs
            paras = ch.get("paragraphs") or ch.get("sections") or ch.get("content") or ch.get("original") or []
            if isinstance(paras, str):
                paras = [paras]
            for p in paras:
                txt = ""
                note = ""
                if isinstance(p, str):
                    txt = p
                elif isinstance(p, dict):
                    txt = p.get("original") or p.get("text") or p.get("content") or ""
                    note = p.get("note") or p.get("commentary") or p.get("zhu") or ""
                for sent in re.split(r"[。！？；\n]", txt):
                    nk = norm_cjk(sent)
                    if 4 <= len(nk) <= 30:
                        classic_rows.append((nk, sent.strip(), full_title, "", note[:110] if note else ""))
                        nk_t = norm_cjk(CC_S2T.convert(sent))
                        if nk_t != nk:
                            classic_rows.append((nk_t, sent.strip(), full_title, "", note[:110] if note else ""))

    cur.executemany(
        "INSERT OR IGNORE INTO classics (k, quote, source_title, excavated_note, early_commentary) VALUES (?, ?, ?, ?, ?);",
        classic_rows,
    )

    # 3. High-precision curated entries for the most famously distorted classical phrases!
    curated = [
        (
            "中庸",
            "《礼记·中庸》 / 《论语·雍也》",
            "东汉郑玄古注：“名曰中庸者，以其记中和之为用也；庸，用也。” 三国何晏集解：“庸，常也，中和可常行之道。”",
            "不被两边极端噪音带偏、每次出手精准命中当下动态靶心（中），并把这套精准手感变成日常可复用的恒定基本功（庸=用也、常也）。",
            "现代白话因“平庸/庸俗”把“庸”彻底污染，篡改成“不敢拔尖、站50分和稀泥当老好人”的算术折中主义。",
            "[中] 甲骨文为靶心插旗（命中动态靶心），段玉裁斥俗本训“和”为讹；[庸]《说文》“用也，常也”，古无平庸低劣义。",
        ),
        (
            "反者道之动",
            "《老子》第40章",
            "战国郭店楚简直接写作「返者道之动」；西汉马王堆帛书作「反者道之动」（古“反”即“返”本字）。",
            "循环折返、向相反一端回归，才是天道（客观规律）运转的真实动力。讲的是万物盛极必折返的物理周期律。",
            "现代白话常望文生义误读为“造反/刻意唱反调”，或被鸡汤篡改成“故意示弱吃亏就能占便宜”的权谋术。",
            "[反] 甲骨/楚简同“返”（循环返回、周期折返），绝非现代“反叛对抗”。",
        ),
        (
            "弱者道之用",
            "《老子》第40章",
            "郭店楚简、马王堆帛书均与今本合，“弱”古指柔韧不僵硬（如初生草木、流水）。",
            "柔韧、不僵死、留有余地，才是规律发挥作用的方式（如同弓弦柔韧才能发力，僵硬必折）。",
            "后世常曲解为“当软柿子、窝囊退让、弱者有理”的消极阿Q哲学。",
            "[弱]《说文》“桡也”，指草木嫩枝柔韧有弹性，非“软弱无能”。",
        ),
        (
            "反者道之动弱者道之用",
            "《老子》第40章",
            "郭店楚简首字作「返者道之动，弱者道之用」，一字点破“反=返”。",
            "周期循环折返是规律的运动方式，保持柔韧不僵化是规律的发力方式。",
            "常被割裂误读为“反叛对抗”或“窝囊示弱”的心灵鸡汤。",
            "[反] 楚简作“返”（周期回归）；[弱] 柔韧有弹性，非懦弱。",
        ),
        (
            "大器晚成",
            "《老子》第41章",
            "⚠️ 重大改字铁证：战国郭店楚简与西汉马王堆帛书甲乙本全部写作「大器免成」！",
            "帛书/楚简原义「大器免成」：真正宏大的器局从不被固定模具锁死、不拘泥于世俗所谓的“定型完成”（与下文“大音希声，大象无形”完全同构）。",
            "后世篡改一字为「大器晚成」，彻底沦为劝年轻人熬资历、吃苦等老的安慰剂与顺从话术。",
            "[免] 帛书/楚简原字，义为“免于定型/不被框死”，后人臆改为“晚”。",
        ),
        (
            "大器免成",
            "《老子》第41章（帛书/楚简原本）",
            "战国郭店楚简、西汉马王堆帛书原貌均为「大器免成」，通行本被后人改为「大器晚成」。",
            "真正顶级的器局不局限于固定成形的边界（正如大象无形，一旦固定成某种小器皿就有了上限）。",
            "通行本改为“大器晚成”，把空间维度的“无边界”降维成了时间维度的“老了才成功”。",
            "[免] 不受固定成型约束；[器] 有具体形制边界的器具。",
        ),
        (
            "生于忧患死于安乐",
            "《孟子·告子下》",
            "通行本原句作“然后知生于忧患，而死于安乐也”（东汉赵岐注）。",
            "客观生存反馈机制：外部危机（负反馈）会逼迫人激活警觉与心力而存活；毫无警觉的麻木沉溺会导致系统衰败。",
            "被后世东亚规训因果倒置，篡改成“没苦硬吃=美德、此刻过得舒服松弛=有罪/快完蛋了”的焦虑PUA牢笼。",
            "[忧患] 客观外部风险信号（触发迭代的引子，而非目标本身）；[安乐] 丧失外部感知的麻木停滞。",
        ),
        (
            "动心忍性",
            "《孟子·告子下》",
            "东汉赵岐原注：“所以惊动其心，坚忍其性”；《说文》：“忍，能也。”",
            "激活心的敏锐觉察（动心），锤炼本性的强悍执行力与定力（忍性——《说文》“忍，能也”，段注“能兽坚中，敢于行止曰能/忍”）。",
            "南宋朱熹《性理吟》改成“处顺不如常处逆”，现代更曲解为“窝囊忍气吞声、压抑本性受虐”。",
            "[忍]《说文》本义“能也”（坚韧强悍的能耐与自控力），绝非现代“委曲求全受气”。",
        ),
        (
            "吾生也有涯而知也无涯",
            "《庄子·养生主》",
            "⚠️ 断章取义重灾区：庄子紧接着下半句原文是「以有涯随无涯，殆已！」",
            "人的生命精力有限，而外界知识信息无穷无尽；拿有限的生命去盲目追逐无限的外界信息，必死无疑（殆已）！庄子原意是警告人停止无效信息过载。",
            "现代学校牌匾故意砍掉后半句「殆已」，180度篡改成“生命有限所以要拼命死读书学到死”的鸡汤口号。",
            "[殆] 危险、疲困致死；[知] 向外追逐的心智巧伪与碎知识。",
        ),
        (
            "天地不仁以万物为刍狗",
            "《老子》第5章",
            "马王堆帛书作「天地不仁，以万物为刍狗」；魏晋王弼注：“天地任自然，无为无造，万物自相治理。”",
            "天地没有偏私的道德煽情（不搞儒家偏爱式的“仁”），万物像祭祀用的草扎狗——用时尊摆、用完归土，一切按客观规律自生自灭，绝不偏袒干涉。",
            "常被现代网文彻底看反，曲解成“天地残酷无情，把苍生当猪狗一样肆意虐杀践踏”。",
            "[不仁] 不做主观情感偏私；[刍狗] 结草为狗用于祭祀，喻一视同仁、不加主观好恶。",
        ),
        (
            "无为而无不为",
            "《老子》第37/48章",
            "⚠️ 重大出土还原：马王堆帛书甲乙本与郭店楚简均作「无为而无以为」（根本不是“无不为”）！",
            "帛书/楚简原意「无为而无以为」：不妄加违背规律的强行干预（无为），更不带着主观私欲刻意造作（无以为）。",
            "后世通行本改成「无为而无不为」，被权谋学曲解成“表面装躺平、暗地里什么目的都能搞到手”的厚黑术。",
            "[为] 违背自然本性的强行造作/瞎折腾，非“不干活躺平”。",
        ),
        (
            "执古之道以御今之有",
            "《老子》第14章",
            "⚠️ 马王堆帛书甲乙本全部写作「执今之道，以御今之有」！",
            "帛书原义：紧紧抓住【当下】正在运转的真实规律（执今之道），去驾驭当下的具体现实（御今之有）！老子极其重当下实证。",
            "后世崇古派把“今”篡改成「执古之道」，硬生生把道家活在当下的实证精神改成了“死抱老祖宗古法教条”。",
            "[今] 帛书甲乙本铁证原字为“今”，通行本被后世复古派改为“古”。",
        ),
        (
            "民可使由之不可使知之",
            "《论语·泰伯》",
            "郭店楚简《尊德义》出土同源句：「民可使道之，而不可使知之……民可道也，而不可强也。」",
            "楚简铁证揭开真义：百姓可以通过规律引导他们去践行（由/道），但由于认知门槛客观存在，没法强行让所有人瞬间理解底层原理（陈述客观认知带宽事实，而非禁止百姓知道）。",
            "后世专制统治者及近代批孔将其篡改/定性为“愚民政策：只许老百姓当牛马干活，严禁老百姓开民智”。",
            "[可/不可] 古汉语表客观“能够/做不到”，非行政命令“准许/禁止”。",
        ),
        (
            "大道废有仁义",
            "《老子》第18章",
            "郭店楚简作「故大道废，安有仁义」；马王堆帛书作「故大道废，案有仁义」。",
            "恰恰因为底层的自然秩序（大道）崩坏了，社会才开始天天把“仁义道德”挂在嘴边标榜规训（缺什么才拼命喊什么）。",
            "后世儒教合流者常强行圆场，把老子这句辛辣的扒皮反讽曲解成“仁义是仅次于大道的美好补充”。",
            "[安/案] 楚简与帛书虚词，义为“于是、乃”（因果讽刺语气更重）。",
        ),
        (
            "学而时习之不亦说乎",
            "《论语·学而》",
            "《说文》：“习，数飞也”（雏鸟反复振翅试飞）；皇侃疏：“习是修故之称，谓身行之也。”",
            "学到一个认知后，在恰当的现实场景中亲自上手实操验证（时习=按时势去实战试飞），验证通了岂不是由衷通透愉悦（说=悦）！",
            "现代应试教育把“习”矮化成“做卷子刷题背书复习”，把知行验证的爽感变成了题海苦役。",
            "[习] 甲骨/《说文》从羽，本义“小鸟反复振翅实操试飞”，即现实验证，非“死背复习”。",
        ),
        (
            "知行合一",
            "王阳明《传习录》卷上",
            "王阳明原话：“知是行的主意，行是知的功夫；知是行之始，行是知之成。未有知而不行者，知而不行，只是未知。”",
            "真懂与行动本来就是同一件事的两个切面（如被火烫过，看见火的瞬间手自动缩回，不需要中间再动员“我要不要缩手”）。凡是嘴上说懂了却没行动的，根本就还没真懂（只是未知）。",
            "现代职场鸡汤常曲解为“先把理论背熟，再咬牙逼自己去执行落实”的两张皮口号（阳明恰恰批判把知和行拆成两步）。",
            "[知] 本体良知与真切体感认知，非二手书本概念知识。",
        ),
        (
            "格物致知",
            "《礼记·大学》",
            "东汉郑玄古注：“格，来也”；宋朱熹改为“穷至事物之理”；明王阳明还原为“格者，正也；物者，事也”。",
            "先秦至汉注本义倾向于：感通/亲历具体事物的实情（物=具体事变），使心智抵达清醒真知（或阳明“在具体事上修正念头偏差”）。",
            "宋明理学将其僵化为“对着竹子枯坐七天想天理”，近代又被强行附会成西方近代自然科学实验。",
            "[格] 古有“至、来、正、量度”多训；[物] 古指具体人事行为，非仅死物。",
        ),
        (
            "三思而后行",
            "《论语·公冶长》",
            "⚠️ 断章取义：原文完整对话是「季文子三思而后行。子闻之，曰：‘再，斯可矣！’」",
            "鲁国大夫季文子每件事反复算计三遍才行动；孔子听后直接吐槽否定：“想两遍（正反看清）就够了！”孔子恰恰反对过度内耗算计导致不敢出手。",
            "后世砍掉孔子说的「再，斯可矣」，反过来把孔子批评的“三思而后行”当成圣人教人瞻前顾后、反复犹豫的金句。",
            "[再] 两次（正反权衡即止）；三思过多则流于私心算计与内耗。",
        ),
        (
            "以德报怨",
            "《论语·宪问》",
            "⚠️ 180度篡改：原文别人问「以德报怨，何如？」孔子当场反驳：「何以报德？以直报怨，以德报德！」",
            "孔子明确反对“以德报怨”！孔子原厂主张是「以直报怨，以德报德」——对伤害你的人用公正锋利的直道回击，把恩德留给真正对你好的人。",
            "后世老好人道德绑架彻底篡改孔子原意，把孔子亲口否定的“以德报怨”塞进传统美德逼受害者大度原谅。",
            "[直] 公平正直、不曲意讨好；孔子原话是严厉驳斥“以德报怨”。",
        ),
        (
            "父母在不敢远游",
            "《论语·里仁》",
            "⚠️ 漏掉核心后半句：原文是「父母在，不远游，游必有方。」",
            "父母健在时不毫无音讯地盲目流浪，如果要远行闯荡，必须有明确的方向、落脚处并让家人知晓安心（游必有方）。",
            "常被砍掉「游必有方」，变成束缚年轻人离乡发展的道德枷锁。",
            "[方] 常处、明确的方向与去处。",
        ),
        (
            "无毒不丈夫",
            "民间俗语 / 元明戏曲流变",
            "唐宋原句作「量小非君子，无度不丈夫」（《增广贤文》早期异本及宋元话本）。",
            "没有宽宏气度与格局（无度），算不上顶天立地的大丈夫（与上句“量小非君子”严丝合缝对仗：“量”对“度”）。",
            "后世音近讹变并混入黑厚学，篡改成「无毒不丈夫」（心狠手辣才算男人），连对仗都毁了。",
            "[度] 胸襟器度（中古音与“毒”相近致俗传讹变）。",
        ),
    ]

    cache_rows = []
    for sent, src, exc, orig_m, dist_m, keys_m in curated:
        nk = norm_cjk(sent)
        cache_rows.append((nk, sent, src, exc, orig_m, dist_m, keys_m, "curated"))
        nk_t = norm_cjk(CC_S2T.convert(sent))
        if nk_t != nk:
            cache_rows.append((nk_t, CC_S2T.convert(sent), src, exc, orig_m, dist_m, keys_m, "curated"))

    cur.executemany(
        """INSERT OR REPLACE INTO sentence_cache
           (k, sentence, source_title, excavated_note, original_meaning, modern_distortion, key_chars, updated_at)
           VALUES (?, ?, ?, ?, ?, ?, ?, ?);""",
        cache_rows,
    )
    print(f"Loaded classics quotes: {len(classic_rows)}, curated distortion-busters: {len(cache_rows)}")


def main():
    ensure_all_sources()
    glyph_map = parse_makemeahanzi()
    shuowen_map = parse_shuowen_duanzhu()
    wl_py, wl_senses, wl_warn = parse_wangli()
    cy_py, cy_senses = parse_ciyuan3()
    hd_early, hd_late = parse_hanyudacidian()
    tj_map, wyw_map = parse_tongjia_and_wyw()
    xh_py, xh_mod = parse_modern_xinhua()

    # Collect universe of headwords
    all_raw_keys = set()
    for d in (shuowen_map, wl_senses, cy_senses, hd_early, wyw_map, tj_map):
        all_raw_keys.update(d.keys())

    print(f"Synthesizing unified entries across {len(all_raw_keys)} classical headwords ...")

    # Build canonical records keyed by lookup string `k` (supporting both Simplified and Traditional!)
    # When multiple traditional words map to one simplified key (e.g. 發/髮 -> 发), merge cleanly if distinct.
    records = {}

    def build_one(hw: str):
        hw_t = CC_S2T.convert(hw)
        hw_s = CC_T2S.convert(hw)

        # Pinyin priority: WangLi -> Xinhua (simplified/orig)
        py = wl_py.get(hw) or wl_py.get(hw_t) or wl_py.get(hw_s) or xh_py.get(hw_s) or xh_py.get(hw) or ""

        # 1. Etymology (Glyph structure + Shuowen Duanzhu)
        et_parts = []
        gl = glyph_map.get(hw) or glyph_map.get(hw_s) or glyph_map.get(hw_t)
        if gl and len(hw) == 1:
            et_parts.append(gl)
        sw = shuowen_map.get(hw) or shuowen_map.get(hw_t) or shuowen_map.get(hw_s)
        if sw and len(hw) == 1:
            et_parts.append(sw)
        etym = " ｜ ".join(et_parts)

        # 2. Original Ancient Meaning priority:
        #    Single char: WangLi -> Ciyuan3 -> AncientChineseJSON -> HanyuDaCidian early
        #    Multi-char word: Ciyuan3 (pre-1840!) -> HanyuDaCidian early -> WangLi -> AncientChineseJSON
        anc_parts = []
        srcs = []
        if sw and len(hw) == 1:
            srcs.append("说文段注")

        if len(hw) == 1:
            wl = wl_senses.get(hw) or wl_senses.get(hw_t) or wl_senses.get(hw_s)
            cy = cy_senses.get(hw) or cy_senses.get(hw_t)
            wyw = wyw_map.get(hw_s) or wyw_map.get(hw)
            hd = hd_early.get(hw) or hd_early.get(hw_t) or hd_early.get(hw_s)
            if wl:
                anc_parts.append(wl)
                srcs.append("王力古汉语")
            elif cy:
                anc_parts.append(cy)
                srcs.append("辞源3")
            if wyw and not wl:
                anc_parts.append("《文言》" + wyw)
            if not anc_parts and hd:
                anc_parts.append(hd)
                srcs.append("汉语大词典")
        else:
            cy = cy_senses.get(hw) or cy_senses.get(hw_t) or cy_senses.get(hw_s)
            hd = hd_early.get(hw) or hd_early.get(hw_t) or hd_early.get(hw_s)
            wl = wl_senses.get(hw) or wl_senses.get(hw_t)
            wyw = wyw_map.get(hw_s) or wyw_map.get(hw)
            if cy:
                anc_parts.append(cy)
                srcs.append("辞源3(1840前)")
            if hd and (not cy or len(cy) < 45):
                anc_parts.append(hd)
                srcs.append("汉语大词典")
            elif not cy and wl:
                anc_parts.append(wl)
                srcs.append("王力古汉语")
            elif not cy and not hd and wyw:
                anc_parts.append("《文言》" + wyw)

        ancient_meaning = "\n".join(anc_parts).strip()

        # 3. Tongjiazi
        tj = tj_map.get(hw) or tj_map.get(hw_t) or tj_map.get(hw_s) or ""
        if tj:
            srcs.append("北师大通假库")

        # 4. Modern Meaning & Distortion Warning Contrast
        mod_parts = []
        ww = wl_warn.get(hw) or wl_warn.get(hw_t) or wl_warn.get(hw_s)
        if ww:
            mod_parts.append("⚠️ 古今辨异：" + ww)
        xm = xh_mod.get(hw_s) or xh_mod.get(hw)
        if xm:
            mod_parts.append("今主流义：" + xm)
            srcs.append("现代对照")
        hl = hd_late.get(hw) or hd_late.get(hw_t) or hd_late.get(hw_s)
        if hl and not ww:
            mod_parts.append("后世流变：" + hl)

        modern_contrast = "\n".join(mod_parts).strip()

        if not etym and not ancient_meaning and not tj:
            return None

        disp_hw = hw
        if hw_s != hw_t and hw == hw_t:
            disp_hw = f"{hw_s}（{hw_t}）"

        return (disp_hw, py, etym, ancient_meaning, tj, modern_contrast, " · ".join(dict.fromkeys(srcs)))

    # Process traditional/original keys; index under both original key and simplified key
    for hw in all_raw_keys:
        rec = build_one(hw)
        if not rec:
            continue
        # Store exact key
        if hw not in records or len(rec[3]) + len(rec[2]) > len(records[hw][3]) + len(records[hw][2]):
            records[hw] = rec
        # Also store simplified key if different
        hw_s = CC_T2S.convert(hw)
        if hw_s != hw:
            if hw_s not in records:
                records[hw_s] = rec
            else:
                # Prefer the entry that actually has WangLi / Shuowen / Ciyuan richness
                old = records[hw_s]
                old_score = (200 if old[2] else 0) + (150 if "《王力" in old[3] or "《辞源" in old[3] else 0) + len(old[3])
                new_score = (200 if rec[2] else 0) + (150 if "《王力" in rec[3] or "《辞源" in rec[3] else 0) + len(rec[3])
                if new_score > old_score:
                    records[hw_s] = rec

    if os.path.exists(DB_PATH):
        os.remove(DB_PATH)

    conn = sqlite3.connect(DB_PATH)
    cur = conn.cursor()
    cur.execute("PRAGMA synchronous = OFF;")
    cur.execute("PRAGMA journal_mode = WAL;")

    cur.execute("""
        CREATE TABLE entries (
            k TEXT PRIMARY KEY,
            headword TEXT NOT NULL,
            pinyin TEXT,
            etymology TEXT,
            ancient_meaning TEXT,
            tongjia TEXT,
            modern_contrast TEXT,
            sources TEXT
        ) WITHOUT ROWID;
    """)

    cur.execute("""
        CREATE TABLE classics (
            k TEXT PRIMARY KEY,
            quote TEXT NOT NULL,
            source_title TEXT,
            excavated_note TEXT,
            early_commentary TEXT
        ) WITHOUT ROWID;
    """)

    cur.execute("""
        CREATE TABLE sentence_cache (
            k TEXT PRIMARY KEY,
            sentence TEXT NOT NULL,
            source_title TEXT,
            excavated_note TEXT,
            original_meaning TEXT,
            modern_distortion TEXT,
            key_chars TEXT,
            updated_at TEXT
        ) WITHOUT ROWID;
    """)

    batch = []
    for k, val in records.items():
        batch.append((k, *val))
        if len(batch) >= 25000:
            cur.executemany(
                "INSERT OR REPLACE INTO entries (k, headword, pinyin, etymology, ancient_meaning, tongjia, modern_contrast, sources) VALUES (?, ?, ?, ?, ?, ?, ?, ?);",
                batch,
            )
            batch.clear()
    if batch:
        cur.executemany(
            "INSERT OR REPLACE INTO entries (k, headword, pinyin, etymology, ancient_meaning, tongjia, modern_contrast, sources) VALUES (?, ?, ?, ?, ?, ?, ?, ?);",
            batch,
        )

    build_classics_and_curated(cur)

    conn.commit()
    cur.execute("PRAGMA journal_mode = DELETE;")
    cur.execute("VACUUM;")
    conn.close()

    sz_mb = os.path.getsize(DB_PATH) / (1024 * 1024)
    print(f"SUCCESS! Built {DB_PATH}: {len(records)} lookup keys ({sz_mb:.1f} MB)")


if __name__ == "__main__":
    main()
