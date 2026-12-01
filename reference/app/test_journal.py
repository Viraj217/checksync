import tempfile
import unittest
from datetime import datetime,timedelta
from pathlib import Path
import journal as j

class Acceptance(unittest.TestCase):
    def setUp(self):
        temp=tempfile.TemporaryDirectory(dir=Path(__file__).resolve().parent)
        self.addCleanup(temp.cleanup)
        j.VAULT=Path(temp.name)
        j.APP=j.VAULT/"Check-In"
        j.APP.mkdir()
        j.SETTINGS=j.APP/"settings.json"
        self.start=datetime(2026,11,26,10)
        self.run_at("status",self.start)
    def run_at(self,action,t,*args):
        with j.locked(): return j.run(action,args,t)
    def test_day_and_restart(self):
        path=j.note(self.start.date())
        path.parent.mkdir(parents=True)
        original=b"---\r\ntags: [journal]\r\n---\r\nPersonal writing.\r\n"
        path.write_bytes(original)
        key=j.stamp(self.start)
        self.run_at("save",self.start,key,"Drawing","As intended","")
        once=path.read_bytes()
        self.assertTrue(once.startswith(original))
        self.run_at("save",self.start,key,"Drawing","As intended","")
        self.assertEqual(once,path.read_bytes())
        with path.open("ab") as out:out.write(b"## Later writing\r\nKeep this.\r\n")
        tomorrow=self.start+timedelta(days=1)
        self.assertNotIn("2026-11-26T11:00",self.run_at("status",tomorrow)["pending"])
        with self.assertRaises(ValueError): self.run_at("save",tomorrow,"2026-11-26T11:00","Walking","Drifted","")
        self.assertTrue(path.read_bytes().endswith(b"## Later writing\r\nKeep this.\r\n"))
        self.assertNotIn("2026-11-26T11:00",self.run_at("status",tomorrow)["pending"])
        self.assertFalse(j.note(tomorrow.date()).exists())
    def test_new_note_nudge_and_review(self):
        for hour in (10,11):
            t=self.start.replace(hour=hour)
            self.run_at("save",t,j.stamp(t),"Browsing","Drifted","")
        self.assertTrue(self.run_at("status",t)["nudge"])
        self.assertIn("2 marked Drifted",self.run_at("review",t)["preview"])
        d=str(t.date())
        for _ in range(2): self.run_at("save-review",t,d,"One experiment.")
        body=j.note(t.date()).read_text()
        self.assertIn('day: "[[Thursday]]"',body)
        self.assertEqual(body.count("One experiment."),1)
    def test_schedule_change(self):
        self.run_at("settings",self.start,"10:30","12:30","30","0")
        status=self.run_at("status",self.start+timedelta(hours=2))
        self.assertEqual(status["pending"],["2026-11-26T12:00"])
        self.assertFalse(self.run_at("status",self.start.replace(hour=22))["pending"])
    def test_phone_exchange(self):
        import json
        from uuid import uuid4
        sync=j.VAULT/"Check-In Sync"
        slot=j.stamp(self.start)
        data=dict(slot=slot, flag="As intended",activity="Walking", note="",answered=slot)
        filename=lambda:sync/f"answer-{uuid4()}.json"
        filename().write_text(json.dumps(data))
        self.run_at("status",self.start)
        self.run_at("status",self.start)
        self.assertEqual(json.loads((sync/"state.json").read_text())["completed"],[slot])
        filename().write_text(json.dumps(dict(data,activity="Drawing")))
        self.run_at("status",self.start)
        body=j.note(self.start.date()).read_text()
        self.assertEqual(body.count("Walking"),1)
        self.assertEqual(body.count("Drawing"),1)
        self.assertEqual(len(j.entries(self.start.date())),1)
        bad=filename();bad.write_text("{")
        self.assertEqual(len(self.run_at("status",self.start)["syncWarnings"]),1)
        self.assertIn(slot,json.loads((sync/"state.json").read_text())["completed"])
if __name__=="__main__":unittest.main()
