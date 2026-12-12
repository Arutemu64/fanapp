import logging

import pytest

from fanfan.adapters.debug.logging import JobLogFilter

pytestmark = pytest.mark.unit


@pytest.mark.parametrize("action", ["starting_job", "ending_job", "jobs_deferred"])
def test_job_arguments_do_not_reach_logs(action: str) -> None:
    job = {"id": 123, "task_name": "example", "task_kwargs": {"body": "private"}}
    fields: dict[str, object] = {"name": "procrastinate.worker", "action": action}
    if action == "jobs_deferred":
        fields.update(msg="Deferred one job", jobs=[job])
    else:
        fields.update(msg="Job example(body='private')")
        if action == "starting_job":
            fields.update(job=job)
    record = logging.makeLogRecord(fields)
    assert JobLogFilter().filter(record)
    assert "private" not in record.getMessage()
    assert "private" not in str(vars(record))
