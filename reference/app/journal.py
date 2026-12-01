"""Local journal storage and schedule. All times are in Asia/Kolkata."""
import calendar
import fcntl
import json
import os
import re
import sys
import tempfile
from contextlib import contextmanager
from datetime import datetime, timedelta, time
from pathlib import Path
from zoneinfo import ZoneInfo

ZONE = ZoneInfo("Asia/Kolkata")
APP = Path(__file__).resolve().parent.parent
VAULT = APP.parent / "Obsidian" / "Viraj"
SETTINGS = APP / "settings.json"
FLAGS = ("As intended", "Drifted", "Unsure", "Can't recall")
MARK = re.compile(r"^- \*\*(\d\d:\d\d)\*\* · (.*?) · (As intended|Drifted|Unsure|Can't recall)(.*?) <!-- check-in:(\d{4}-\d\d-\d\dT\d\d:\d\d) -->$", re.M)

def now():
    return datetime.now(ZONE).replace(tzinfo=None)

def stamp(t):
    return t.isoformat(timespec="minutes")

def note(d):
    n = d.day
    suffix = "th" if 10 <= n % 100 <= 20 else {1:"st",2:"nd",3:"rd"}.get(n%10,"th")
    return VAULT / "JORNAL" / str(d.year) / f"{n}{suffix} {calendar.month_name[d.month]} {d.year}.md"

def header(d):
    day = calendar.day_name[d.weekday()]
    return f'---\ncreated: {d} 00:00\nyear: "[[{d.year}]]"\nmonth_name: "[[{calendar.month_name[d.month]}]]"\nweek: "[[{d:%G-W%V}]]"\ndate: "[[{d}]]"\nday: "[[{day}]]"\ntags:\n  - journal\n  - {day}\n---\n'

@contextmanager
def locked():
    with (APP / ".writer.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        yield

def write(path, data, prior):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as tmp:
        name = Path(tmp.name)
        try:
            tmp.write(data)
            tmp.flush()
            os.fsync(tmp.fileno())
            if prior is None:
                os.link(name, path)
            else:
                if path.read_bytes() != prior:
                    raise ValueError("Note changed during save. Please retry.")
                os.chmod(name, path.stat().st_mode & 0o777)
                os.replace(name, path)
        finally:
            name.unlink(missing_ok=True)

def config(t):
    if not SETTINGS.exists():
        first = dict(since=stamp(t), start="09:00", end="21:00", minutes=60, nudge=True)
        write(SETTINGS, json.dumps([first], indent=2).encode(), None)
    return json.loads(SETTINGS.read_text())

def schedule(history, t):
    slots = []
    for i, cfg in enumerate(history):
        since = datetime.fromisoformat(cfg["since"])
        until = datetime.fromisoformat(history[i+1]["since"]) if i+1 < len(history) else t+timedelta(days=1)
        d = since.date()
        while d <= until.date():
            slot = datetime.combine(d, time.fromisoformat(cfg["start"]))
            end = datetime.combine(d, time.fromisoformat(cfg["end"]))
            while slot <= end:
                if since <= slot < until:
                    slots.append(slot)
                slot += timedelta(minutes=cfg["minutes"])
            d += timedelta(days=1)
    return slots

def entries(d):
    p = note(d)
    return list(MARK.finditer(p.read_text())) if p.exists() else []

def insert(d, heading, marker, body):
    p = note(d)
    raw = p.read_bytes() if p.exists() else None
    old = raw.decode() if raw is not None else header(d)
    if marker in old:
        return
    nl = "\r\n" if "\r\n" in old else "\n"
    section = re.search(r"^## " + re.escape(heading) + r"[ \t]*\r?$", old, re.M)
    at = len(old)
    if section:
        following = re.search(r"^#{1,2} ", old[section.end():], re.M)
        if following:
            at = section.end() + following.start()
    block = ("" if section else "## "+heading+"\n\n") + body
    added = nl + block.replace("\n",nl) + nl + nl
    write(p, (old[:at]+added+old[at:]).encode(), raw)

def clean(s):
    return " ".join(s.split()).replace("<!--","&lt;!--").replace(" · "," / ")

def exchange(history, past, t):
    """Linux alone publishes state. Each phone answer has its own immutable file."""
    folder = VAULT / "Check-In Sync"
    folder.mkdir(parents=True, exist_ok=True)
    keys = {stamp(slot) for slot in past}
    days = {slot.date() for slot in past}
    done = {m[5] for d in days for m in entries(d)}
    warnings = []
    for path in sorted(folder.glob("answer-*.json")):
        if not re.fullmatch(r"answer-[a-f0-9-]{36}\.json", path.name):
            continue
        try:
            event = json.loads(path.read_text())
            key, flag = event["slot"], event["flag"]
            if key not in keys or flag not in FLAGS:
                raise ValueError("unknown slot or intention")
            d = datetime.fromisoformat(key).date()
            activity, detail = clean(event["activity"]), clean(event["note"])
            if not activity:
                raise ValueError("missing activity")
            answered = stamp(datetime.fromisoformat(event["answered"]))
            receipt = "<!-- phone:" + path.stem + " -->"
            if note(d).exists() and receipt in note(d).read_text():
                continue
            line = f"- **{key[-5:]}** · {activity} · {flag}"
            if detail:
                line += " · " + detail
            line += " · Answered " + answered.replace("T", " ")
            if key in done:
                body = f"  - Additional phone answer for {key}: {activity} · {flag} · {detail} · Answered {answered} {receipt}"
            else:
                body = line + f" <!-- check-in:{key} -->\n  {receipt}"
            insert(d, "Check-ins", receipt, body)
            done.add(key)
        except (KeyError, ValueError, TypeError, OSError, AttributeError) as error:
            warnings.append(f"{path.name}: {error}")
    target = folder / "state.json"
    data = json.dumps(dict(version=1, schedule=history, completed=sorted(done)), indent=2).encode()
    old = target.read_bytes() if target.exists() else None
    if data != old:
        write(target, data, old)
    return warnings

def run(action, a, t):
    history = config(t)
    cfg = history[-1]
    slots = schedule(history,t)
    if action == "settings":
        start,end,interval,nudge = a
        minutes=int(interval)
        if time.fromisoformat(start)>time.fromisoformat(end) or not 5<=minutes<=720:
            raise ValueError("Choose an end after the start and an interval of 5–720 minutes.")
        prior=SETTINGS.read_bytes()
        history.append(dict(since=stamp(t+timedelta(minutes=1)),start=start,end=end,minutes=minutes,nudge=nudge=="1"))
        write(SETTINGS,json.dumps(history,indent=2).encode(),prior)
        return {}
    past = [s for s in slots if s<=t]
    current = past[-1] if past else None
    if current:
        rule = next(c for c in reversed(history) if c["since"] <= stamp(current))
        if t >= current + timedelta(minutes=rule["minutes"]):
            current = None
    if action == "save":
        key,activity,flag,detail=a
        slot=datetime.fromisoformat(key)
        if slot!=current or flag not in FLAGS or not clean(activity):
            raise ValueError("Select a due prompt and enter an activity.")
        marker=f"<!-- check-in:{key} -->"
        line=f"- **{slot:%H:%M}** · {clean(activity)} · {flag}"
        if clean(detail): line+=" · "+clean(detail)
        if stamp(t)!=key: line+=f" · Answered {stamp(t).replace('T',' ')}"
        insert(slot.date(),"Check-ins",marker,line+" "+marker)
        return {}
    if action == "save-review":
        day,body=a
        d=datetime.fromisoformat(day).date()
        marker=f"<!-- check-in-review:{d} -->"
        insert(d,"Weekly review",marker,body.strip()+"\n"+marker)
        return {}
    past = [s for s in slots if s<=t]
    warnings = exchange(history,past,t)
    dates = sorted({s.date() for s in past})
    records = {m[5]:m for d in dates for m in entries(d)}
    if action == "review":
        recent=[s for s in past if s.date()>=t.date()-timedelta(days=6)]
        rows=[records[stamp(s)] for s in recent if stamp(s) in records]
        return dict(day=str(t.date()),preview=f"{len(recent)} scheduled · {len(rows)} answered · {sum(m[3]=='Drifted' for m in rows)} marked Drifted\n\n"+"\n".join(m[5]+"  "+m[2]+" · "+m[3]+m[4] for m in rows))
    if action!="status": raise ValueError("Unknown action")
    pending=[stamp(current)] if current and stamp(current) not in records else []
    recent=[records.get(stamp(s)) for s in past[-2:]]
    nudge=cfg["nudge"] and len(recent)==2 and all(m and m[3]=="Drifted" for m in recent)
    receipt = records.get(stamp(current)) if current else None
    return dict(receipt=dict(slot=receipt[5],activity=receipt[2],flag=receipt[3]) if receipt else None, syncWarnings=warnings, pending=pending, next=next((stamp(s) for s in slots if s>t),""), cfg=cfg, nudge=bool(nudge), latest=stamp(past[-1]) if past else "", completed=sum(stamp(s) in records for s in past if s.date()==t.date()))

if __name__=="__main__":
    try:
        with locked(): print(json.dumps(run(sys.argv[1],sys.argv[2:],now())))
    except Exception as e:
        sys.exit(str(e))
