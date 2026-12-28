"""Render disposable Compose projects without starting a Docker daemon."""

import json
import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


@unittest.skipUnless(shutil.which("docker"), "Docker Compose is required")
class ComposeTest(unittest.TestCase):
    def test_database_consumers_agree_with_shell_overrides(self):
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            shutil.copyfile(ROOT / ".env.example", project / ".env")
            overrides = {
                "Database__Name": "custom_db",
                "Database__User": "custom_owner",
                "Database__Password": "synthetic",
            }
            for overlay in ("dev", "prod"):
                with self.subTest(overlay=overlay):
                    output = subprocess.check_output(
                        [
                            "docker", "compose", "--project-directory", directory,
                            "-f", ROOT / "compose.yaml",
                            "-f", ROOT / f"deploy/compose.{overlay}.yaml",
                            "--profile", "ops", "config", "--format", "json",
                        ],
                        cwd=project,
                        env={
                            "PATH": os.environ["PATH"],
                            "HOME": os.environ["HOME"],
                            "LOCAL_UID": "1000",
                            "IMAGE_TAG": "fixture",
                            **overrides,
                        },
                    )
                    services = json.loads(output)["services"]
                    api = services["api"]["environment"]
                    db = services["db"]["environment"]
                    backup = services["pgbackup"]["environment"]
                    for key, init, dump in (
                        ("Database__Name", "POSTGRES_DB", "POSTGRES_DB"),
                        ("Database__User", "APP_USER", "POSTGRES_USER"),
                        ("Database__Password", "APP_PASSWORD", "POSTGRES_PASSWORD"),
                    ):
                        self.assertEqual(api[key], overrides[key])
                        self.assertEqual(db[init], overrides[key])
                        self.assertEqual(backup[dump], overrides[key])
                    self.assertNotEqual(db["POSTGRES_USER"], api["Database__User"])
