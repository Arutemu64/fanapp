#!/usr/bin/env python3
from pydantic_settings.exceptions import SettingsError

from fanfan.common.paths import REPO_ROOT
from fanfan.main.bootstrap import bootstrap

if __name__ == "__main__":
    try:
        bootstrap(REPO_ROOT)
    except (OSError, TypeError, ValueError, SettingsError) as exc:
        msg = f"Bootstrap failed. {exc}"
        raise SystemExit(msg) from None
    print("Bootstrap complete. Run just doctor, then just dev and just demo.")
