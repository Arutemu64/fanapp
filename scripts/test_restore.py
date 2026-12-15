"""Exercise the recovery script without a Docker daemon."""

import subprocess
import tempfile
import unittest
from pathlib import Path


class RestoreTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.dump = self.root / "backup file.dump"
        self.dump.write_bytes(b"fixture")
        docker = self.root / "docker"
        docker.write_text("""#!/bin/sh
echo "$*" >> calls
case "$*" in
    *pg_catalog.pg_tables*) echo "$TABLE" ;;
    *POSTGRES_DB*) cat > /dev/null; echo fanfan ;;
    *'psql '*postgres*) cat >> calls ;;
esac
if [ -n "$FAIL" ]; then
    case "$*" in *"$FAIL"*) exit 1 ;; esac
fi
""")
        docker.chmod(0o700)

    def invoke(self, mode="restore", fail="", answer="fanfan", table="schedule"):
        script = Path(__file__).with_name("restore.sh").resolve()
        result = subprocess.run(
            ["sh", script, mode, self.dump],
            cwd=self.root,
            env={"PATH": f"{self.root}:/usr/bin:/bin", "FAIL": fail, "TABLE": table},
            capture_output=True,
            text=True,
            input=answer + "\n",
        )
        log = self.root / "calls"
        calls = log.read_text() if log.exists() else ""
        self.assertNotIn("compose start", calls)
        return result, calls

    def test_missing_dump(self):
        self.dump.unlink()
        result, calls = self.invoke()
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse(calls)

    def test_failure_before_cutover(self):
        for step in ("--list", "createdb", "--single-transaction", "public.users"):
            with self.subTest(step=step):
                result, calls = self.invoke(fail=step)
                self.assertNotEqual(result.returncode, 0)
                self.assertNotIn("compose stop", calls)
                self.assertNotIn("ALTER DATABASE", calls)

    def test_check_only(self):
        result, calls = self.invoke("verify")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("dropdb", calls)
        self.assertNotIn("compose stop", calls)
        self.assertNotIn("ALTER DATABASE", calls)

    def test_legacy_schedule(self):
        for mode in ("verify", "restore"):
            with self.subTest(mode=mode):
                result, calls = self.invoke(mode, table="schedule_events")
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertIn("FROM public.schedule_events", calls)
                self.assertLess(
                    calls.index("alembic_version"), calls.index("pg_tables")
                )

    def test_missing_or_ambiguous_schedule(self):
        for table in ("", "schedule\nschedule_events"):
            with self.subTest(table=table):
                result, calls = self.invoke(table=table)
                self.assertNotEqual(result.returncode, 0)
                self.assertNotIn("compose stop", calls)

    def test_declined(self):
        result, calls = self.invoke(answer="other")
        self.assertNotEqual(result.returncode, 0)
        self.assertNotIn("compose stop", calls)

    def test_stop_failure(self):
        result, calls = self.invoke(fail="compose stop")
        self.assertNotEqual(result.returncode, 0)
        self.assertNotIn("ALTER DATABASE", calls)

    def test_cutover_failure(self):
        result, _ = self.invoke(fail="--dbname=postgres")
        self.assertNotEqual(result.returncode, 0)

    def test_cutover_preserves_original(self):
        result, calls = self.invoke()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertLess(calls.index("public.users"), calls.index("compose stop"))
        self.assertEqual(calls.count("ALTER DATABASE"), 2)
        self.assertIn("BEGIN;", calls)
        self.assertIn("COMMIT;", calls)
        self.assertNotIn("dropdb", calls)
