import json
import sys
import tempfile
from datetime import datetime
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"reference/app"))
import journal
source=Path(sys.argv[1])
with tempfile.TemporaryDirectory() as tmp:
    journal.VAULT=Path(tmp)
    folder=journal.VAULT/"Check-In Sync"
    folder.mkdir()
    (folder/source.name).write_bytes(source.read_bytes())
    a=json.loads(source.read_bytes())
    slot=datetime.fromisoformat(a["slot"])
    path=journal.note(slot.date())
    path.parent.mkdir(parents=True)
    path.write_text("# Existing journal text\n")
    for _ in range(2):
        assert not journal.exchange([], [slot],slot)
    body=path.read_text()
    assert body.startswith("# Existing journal text\n") and body.count("<!-- check-in:")==1 and a["activity"] in body
    print("PASS Windows export imported twice with one Linux journal entry, existing text preserved")
