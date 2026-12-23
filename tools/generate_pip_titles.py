#!/usr/bin/env python3
"""Build the embedded list of localized Picture-in-Picture window titles.

Chromium and Firefox both give their PiP window a fixed, localized title:
  * Chromium: chrome/app/generated_resources.grd (IDS_PICTURE_IN_PICTURE_TITLE_TEXT)
  * Firefox:  toolkit/pictureinpicture/pictureinpicture.ftl (pictureinpicture-player-title)

The generated C# file is checked in, so building ClosePip never needs network
access. Re-run this script only when refreshing the title list.
"""

from __future__ import annotations

import argparse
import concurrent.futures
import html
import json
import re
import unicodedata
import urllib.parse
import urllib.request
from pathlib import Path

CHROMIUM_RAW = "https://raw.githubusercontent.com/chromium/chromium/main/chrome/app/resources/"
CHROMIUM_API = "https://api.github.com/repos/chromium/chromium/contents/chrome/app/resources?ref=main"
FIREFOX_RAW = "https://raw.githubusercontent.com/mozilla-l10n/firefox-l10n/main/"
FIREFOX_API = "https://api.github.com/repos/mozilla-l10n/firefox-l10n/contents?ref=main"
FIREFOX_FTL = "{locale}/toolkit/toolkit/pictureinpicture/pictureinpicture.ftl"


def fetch(url: str, proxy: str | None) -> bytes:
    handlers = []
    if proxy:
        handlers.append(urllib.request.ProxyHandler({"http": proxy, "https": proxy}))
    opener = urllib.request.build_opener(*handlers)
    request = urllib.request.Request(url, headers={"User-Agent": "ClosePip-title-generator"})
    with opener.open(request, timeout=45) as response:
        return response.read()


def fetch_text(url: str, proxy: str | None) -> str:
    return fetch(url, proxy).decode("utf-8")


def strip_markup(value: str) -> str:
    return html.unescape(re.sub(r"<[^>]+>", "", value)).strip()


def clean_title(value: str) -> str:
    # Collapse whitespace and drop invisible formatting characters. The C#
    # matcher performs the same normalization before comparing titles.
    value = "".join(ch for ch in value if unicodedata.category(ch) != "Cf")
    return " ".join(value.split())


def key_for(value: str) -> str:
    value = clean_title(value).casefold()
    value = re.sub(r"[\-\u2010-\u2015\u2212]", " ", value)
    return " ".join(value.split())


def chromium_titles(proxy: str | None) -> tuple[list[str], list[str]]:
    listing = json.loads(fetch_text(CHROMIUM_API, proxy))
    locales = sorted(
        item["name"][len("generated_resources_") : -len(".xtb")]
        for item in listing
        if item["name"].startswith("generated_resources_") and item["name"].endswith(".xtb")
    )

    # There is no en-US .xtb (it is the source language), so use en-GB to
    # discover the translation ids that mean "Picture in picture".
    english = fetch_text(CHROMIUM_RAW + "generated_resources_en-GB.xtb", proxy)
    wanted_ids: set[str] = set()
    for match in re.finditer(r'<translation id="(\d+)">(.*?)</translation>', english, re.S):
        text = strip_markup(match.group(2))
        if re.fullmatch(r"picture[ -]in[ -]picture", text, re.I):
            wanted_ids.add(match.group(1))
    if not wanted_ids:
        raise RuntimeError("Could not find the Chromium PiP title translation ids")

    def one(locale: str) -> list[str]:
        try:
            text = fetch_text(CHROMIUM_RAW + f"generated_resources_{locale}.xtb", proxy)
        except Exception as exc:  # a missing locale must not discard the rest
            print(f"warning: Chromium {locale}: {exc}")
            return []
        values = []
        for match in re.finditer(r'<translation id="(\d+)">(.*?)</translation>', text, re.S):
            if match.group(1) in wanted_ids:
                title = clean_title(strip_markup(match.group(2)))
                if title:
                    values.append(title)
        return values

    titles: list[str] = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        for values in pool.map(one, locales):
            titles.extend(values)
    return titles, sorted(wanted_ids)


def firefox_titles(proxy: str | None) -> list[str]:
    listing = json.loads(fetch_text(FIREFOX_API, proxy))
    locales = sorted(
        item["name"]
        for item in listing
        if item.get("type") == "dir" and item["name"] not in {".github", "en-US"}
    )

    def one(locale: str) -> list[str]:
        url = FIREFOX_RAW + urllib.parse.quote(FIREFOX_FTL.format(locale=locale))
        try:
            text = fetch_text(url, proxy)
        except Exception as exc:
            print(f"warning: Firefox {locale}: {exc}")
            return []
        match = re.search(r"^pictureinpicture-player-title\s*=\s*(.+?)\s*$", text, re.M)
        return [clean_title(match.group(1))] if match else []

    titles: list[str] = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        for values in pool.map(one, locales):
            titles.extend(values)
    return titles


def render(titles: list[str], chromium_ids: list[str]) -> str:
    lines = [
        "// <auto-generated>",
        "// Generated by tools/generate_pip_titles.py from the official Chromium",
        "// and Firefox localization resources. Do not edit by hand.",
        f"// Chromium translation ids: {', '.join(chromium_ids)}",
        "// </auto-generated>",
        "",
        "namespace ClosePip.Core;",
        "",
        "internal static class GeneratedPipTitles",
        "{",
        "    public static readonly string[] RawTitles =",
        "    [",
    ]
    for title in titles:
        lines.append(f"        {json.dumps(title, ensure_ascii=False)},")
    lines.extend(["    ];", "}", ""])
    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--proxy", help="HTTP proxy, e.g. http://localhost:7890")
    parser.add_argument(
        "--output",
        default=str(Path(__file__).resolve().parents[1] / "src" / "ClosePip" / "Core" / "PipTitleCatalog.Generated.cs"),
    )
    args = parser.parse_args()

    chromium, ids = chromium_titles(args.proxy)
    firefox = firefox_titles(args.proxy)
    # A few browsers reuse a localized title that is not present in the
    # resource files (for example macOS-style spellings). Keep the obvious
    # variants as explicit fallbacks.
    explicit = ["Picture in picture", "Picture-in-Picture", "Picture-in-picture", "画中画", "子母畫面"]
    unique: dict[str, str] = {}
    for title in chromium + firefox + explicit:
        title = clean_title(title)
        if title:
            unique.setdefault(key_for(title), title)
    ordered = [unique[key] for key in sorted(unique)]
    Path(args.output).write_text(render(ordered, ids), encoding="utf-8", newline="\n")
    print(f"Wrote {len(ordered)} titles to {args.output}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
