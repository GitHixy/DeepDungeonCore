# explain.py <event.json> [--dry]: posts the changes of a push that come with an explanation to Discord.
# The explanation is the commit's body, in plain words. A commit without one stays in the commit channel only.
# The address comes from CORE_CHANGES_WEBHOOK; without it nothing is posted.
import json, os, re, sys, urllib.request

TRAILER = re.compile(r"^[A-Z][\w-]*-[Bb]y: ")

def embeds(event):
    out = []
    for c in event.get("commits", []):
        subject, _, body = c["message"].partition("\n")
        body = "\n".join(l for l in body.strip().splitlines() if not TRAILER.match(l)).strip()
        if not body or not c.get("distinct", True): continue
        # Lines wrapped for git are one paragraph; list items keep their own line.
        body = re.sub(r"(?<!\n)\n(?![\n\-*])", " ", body)
        out.append({"title": subject[:256], "url": c["url"], "description": body[:4000], "color": 0xD4A853,
                    "timestamp": c["timestamp"], "footer": {"text": "DeepDungeonCore · shared by every deep dungeon plugin"}})
    return out

def main():
    found = embeds(json.load(open(sys.argv[1], encoding="utf-8")))
    print(f"{len(found)} change(s) with an explanation")
    if "--dry" in sys.argv:
        print(json.dumps(found, indent=1, ensure_ascii=False)); return
    hook = os.environ.get("CORE_CHANGES_WEBHOOK")
    if not hook:
        print("CORE_CHANGES_WEBHOOK isn't set: nothing posted"); return
    for e in found:
        data = json.dumps({"embeds": [e], "allowed_mentions": {"parse": []}}).encode()
        # Discord turns Python's own user agent away.
        ask = urllib.request.Request(hook, data, {"Content-Type": "application/json", "User-Agent": "core-changes/1.0"})
        try: urllib.request.urlopen(ask, timeout=20).close()
        except Exception as x: sys.exit(f"Discord didn't take it: {getattr(x, 'code', type(x).__name__)}")

main()
