# behaviour.py [--dry]: shows BEHAVIOUR.md in its Discord channel, one message per section, always the same messages.
# The first run writes them and keeps their ids in data/behaviour-messages.json, with a digest of what they show. Later
# runs edit those whose section changed, write one for a new section at the end and delete the ones left over.
# The address comes from CORE_BEHAVIOUR_WEBHOOK; without it nothing is sent.
import hashlib, json, os, re, sys, time, urllib.error, urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
IDS = ROOT / "data" / "behaviour-messages.json"
LIMIT = 4096
# Longer than this and the run stops with what it has done: the next one goes on from there.
LONGEST_WAIT = 90
PAGE = "https://github.com/GitHixy/DeepDungeonCore/blob/main/BEHAVIOUR.md"


def paragraphs(text):
    """Lines wrapped for git are one paragraph; list items keep their own line."""
    return re.sub(r"(?<!\n)\n(?![\n\-*])", " ", text.strip())


def sections(text):
    """(title, text) of the page's opening and of each ## section."""
    first, *rest = re.split(r"^## ", text.replace("\r\n", "\n"), flags=re.M)
    out = [(first.partition("\n")[0].lstrip("# ").strip(), paragraphs(first.partition("\n")[2]))]
    for s in rest:
        title, _, body = s.partition("\n")
        out.append((title.strip(), paragraphs(body)))
    for title, body in out:
        if len(body) > LIMIT:
            sys.exit(f"'{title}' is {len(body)} characters long, Discord takes {LIMIT}: split it")
    return out


def ask(method, url, embed=None):
    data = None if embed is None else json.dumps({"embeds": [embed], "allowed_mentions": {"parse": []}}).encode()
    # Discord turns Python's own user agent away.
    head = {"Content-Type": "application/json", "User-Agent": "core-behaviour/1.0"}
    for _ in range(5):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, data, head, method=method), timeout=20) as answer:
                raw = answer.read()
                return json.loads(raw) if raw else {}
        except urllib.error.HTTPError as x:
            if x.code == 404: return None
            if x.code != 429: sys.exit(f"Discord didn't take it: {x.code}")
            wait = float(x.headers.get("Retry-After") or 2) + 0.5
            print(f"Discord asks to wait {wait:.0f} s", flush=True)
            if wait > LONGEST_WAIT: sys.exit("Too long: run it again later")
            time.sleep(wait)
        except urllib.error.URLError as x:
            sys.exit(f"Discord can't be reached: {type(x).__name__}")
    sys.exit("Discord keeps asking to wait")


def main():
    found = sections((ROOT / "BEHAVIOUR.md").read_text(encoding="utf-8"))
    embeds = [{"title": t[:256], "description": b, "color": 0xD4A853, **({"url": PAGE} if i == 0 else {})} for i, (t, b) in enumerate(found)]
    print(f"{len(embeds)} messages, the longest {max(len(e['description']) for e in embeds)} characters")
    if "--dry" in sys.argv: return
    hook = os.environ.get("CORE_BEHAVIOUR_WEBHOOK", "").strip()
    if not hook:
        print("CORE_BEHAVIOUR_WEBHOOK isn't set: nothing sent"); return
    hook = hook.split("?")[0].rstrip("/").removesuffix("/github")
    kept = json.loads(IDS.read_text()) if IDS.exists() else []

    def keep():
        IDS.write_text(json.dumps(kept, indent=1) + "\n", newline="\n")

    for i, e in enumerate(embeds):
        shows = hashlib.sha256(json.dumps(e, sort_keys=True).encode()).hexdigest()[:16]
        if i < len(kept):
            if kept[i]["shows"] == shows: continue
            if ask("PATCH", f"{hook}/messages/{kept[i]['id']}", e) is not None:
                kept[i]["shows"] = shows
                keep()
                print(f"edited: {e['title']}", flush=True)
                continue
        made = ask("POST", f"{hook}?wait=true", e)
        if made is None: sys.exit("The webhook is gone")
        kept[i:i + 1] = [{"id": made["id"], "shows": shows}]
        keep()
        print(f"written: {e['title']}", flush=True)
    while len(kept) > len(embeds):
        ask("DELETE", f"{hook}/messages/{kept[-1]['id']}")
        kept.pop()
        keep()


main()
