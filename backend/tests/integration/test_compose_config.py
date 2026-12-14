"""Render both overlays with disposable credentials. No services are started."""

import asyncio
import json
import os
from pathlib import Path
from shutil import copyfile

import pytest

from fanfan.common.paths import REPO_ROOT
from fanfan.main.bootstrap import bootstrap


@pytest.mark.parametrize(
    ("overlay", "filename"),
    [("dev", ".env"), ("dev", "alternate.env"), ("prod", ".env")],
)
async def test_compose_service_environments(
    tmp_path: Path, overlay: str, filename: str
) -> None:
    override = f"deploy/compose.{overlay}.yaml"
    (tmp_path / "deploy").mkdir()
    for name in (".env.example", "compose.yaml", override):
        copyfile(REPO_ROOT / name, tmp_path / name)
    bootstrap(tmp_path)
    env = {"PATH": os.environ["PATH"], "DB__PASSWORD": "test-override"}
    if filename != ".env":
        (tmp_path / ".env").rename(tmp_path / filename)
        env["ENV_FILE"] = filename
    process = await asyncio.create_subprocess_exec(
        "docker",
        "compose",
        "--env-file",
        filename,
        "-f",
        "compose.yaml",
        "-f",
        override,
        "--profile",
        "core",
        "--profile",
        "ops",
        "config",
        "--format",
        "json",
        env=env,
        cwd=tmp_path,
        stdout=asyncio.subprocess.PIPE,
    )
    output, _ = await process.communicate()
    assert process.returncode == 0
    services = json.loads(output)["services"]
    frontend = services["frontend"].get("environment", {})
    assert all(
        key.startswith(("PUBLIC_", "VITE_"))
        or key in {"NODE_ENV", "FRONTEND_PORT", "SVELTE_DEVTOOLS"}
        for key in frontend
    )
    assert all(key.startswith("DB__") for key in services["migration"]["environment"])
    for name in ("migration", "api", "worker"):
        assert services[name]["environment"]["DB__PASSWORD"] == "test-override"
    for name in ("db", "pgbackup"):
        assert services[name]["environment"]["POSTGRES_PASSWORD"] == "test-override"
    if overlay == "prod":
        assert not frontend
        assert services["api"]["environment"]["APP_ENV"] == "prod"
        assert services["worker"]["environment"]["APP_ENV"] == "prod"
    else:
        assert frontend["PUBLIC_SITE_URL"]
        assert "PUBLIC_VAPID_KEY" not in frontend
