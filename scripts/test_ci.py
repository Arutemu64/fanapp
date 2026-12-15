"""Check GitHub policy offline, using the repository's formatted workflow layout."""

import json
import re
import unittest
from pathlib import Path

GITHUB = Path(__file__).resolve().parents[1] / ".github"
CI = (GITHUB / "workflows/ci.yml").read_text()
TITLE = (GITHUB / "workflows/pr-title.yml").read_text()
JOBS = dict(
    re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", CI.split("\njobs:\n")[1], re.M)
)


class WorkflowTests(unittest.TestCase):
    def test_gate_covers_every_validation_job(self) -> None:
        gate = JOBS["ci-ok"]
        needs = gate.split("    needs:", 1)[1].split("    runs-on:", 1)[0]
        self.assertEqual(
            set(re.findall(r"[\w-]+", needs)),
            JOBS.keys() - {"ci-ok", "publish", "release"},
        )
        self.assertIn("if: always()", gate)
        for result in ("failure", "cancelled"):
            self.assertIn(f"contains(needs.*.result, '{result}')", gate)

    def test_publish_requires_a_validated_release_ref(self) -> None:
        publish = JOBS["publish"]
        self.assertIn("needs: ci-ok", publish)
        self.assertIn("github.ref == 'refs/heads/main'", publish.split("    name:")[0])
        self.assertIn("startsWith(github.ref, 'refs/tags/v')", publish)
        self.assertEqual(CI.count("packages: write"), 1)
        self.assertIn("packages: write", publish)
        self.assertIn("needs: publish", JOBS["release"])

    def test_each_publish_attempt_gets_a_distinct_tag(self) -> None:
        self.assertIn(
            "RELEASE_TAG: sha-${{ github.sha }}-${{ github.run_id }}-"
            "${{ github.run_attempt }}",
            CI,
        )
        self.assertIn("type=raw,value=${{ env.RELEASE_TAG }}", JOBS["publish"])
        self.assertIn("flavor: latest=false", JOBS["publish"])
        self.assertNotIn("value=latest", JOBS["publish"])

    def test_required_check_names_and_source(self) -> None:
        rules = json.loads(
            (GITHUB / "rulesets/main-branch-protection.json").read_text()
        )["rules"]
        checks = next(
            r["parameters"]["required_status_checks"]
            for r in rules
            if r["type"] == "required_status_checks"
        )
        names = {
            next(
                line.removeprefix("    name: ")
                for line in job.splitlines()
                if line.startswith("    name: ")
            )
            for job in (JOBS["ci-ok"], TITLE)
        }
        self.assertEqual(
            {(c["context"], c.get("integration_id")) for c in checks},
            {(name, 15368) for name in names},
        )

    def test_runtime_changes_trigger_consumers(self) -> None:
        for area, paths in {
            "backend": [".python-version", "mise.toml"],
            "frontend": [".python-version", "backend/.python-version", "mise.toml"],
            "workflows": [".github/actionlint.yaml"],
        }.items():
            section = JOBS["changes"].split(f"            {area}:\n")[1]
            patterns = re.findall(
                r"^              - '([^']+)'",
                re.split(r"^            [a-z]+:", section, maxsplit=1, flags=re.M)[0],
                re.M,
            )
            for path in paths:
                self.assertIn(path, patterns)
