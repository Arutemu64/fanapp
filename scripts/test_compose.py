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
    def test_app_routing_and_database_overrides(self):
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            shutil.copyfile(ROOT / ".env.example", project / ".env")
            overrides = {
                "APP_PORT": "18080",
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
                    config = json.loads(output)
                    services = config["services"]
                    self.assertEqual(services["app"]["ports"][0]["published"], overrides["APP_PORT"])
                    networks = services["app"]["networks"]
                    self.assertIn("backend-network", networks)
                    if overlay == "dev":
                        self.assertIn("frontend-network", networks)
                        frontend = services["frontend"]["environment"]
                        self.assertEqual(frontend["VITE_API_PROXY_TARGET"], "http://app:8080")
                    else:
                        self.assertNotIn("frontend", services)
                        self.assertNotIn("frontend-network", config["networks"])
                        self.assertIn("fanapp-app", networks["proxy"]["aliases"])

                    app = services["app"]["environment"]
                    db = services["db"]["environment"]
                    backup = services["pgbackup"]["environment"]
                    for key, init, dump in (
                        ("Database__Name", "POSTGRES_DB", "POSTGRES_DB"),
                        ("Database__User", "APP_USER", "POSTGRES_USER"),
                        ("Database__Password", "APP_PASSWORD", "POSTGRES_PASSWORD"),
                    ):
                        self.assertEqual(app[key], overrides[key])
                        self.assertEqual(db[init], overrides[key])
                        self.assertEqual(backup[dump], overrides[key])
                    self.assertNotEqual(db["POSTGRES_USER"], app["Database__User"])
