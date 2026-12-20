---
name: fanfan-migrations
description: Write or review Fanapp EF Core migrations, change the PostgreSQL model or investigate model drift.
paths:
  - "backend/FanFan.Api/Data/**"
---

# FAN FAN migrations

Read [persistence](../../../docs/backend/persistence.md) and check the existing
[model and snapshot](../../../backend/FanFan.Api/Data/). Run these commands from the root.

1. Change the entity and its mapping. Run `just backend-generate AddExample`
   with a descriptive migration name. Review the migration and snapshot together.
2. Check both directions for data loss. For a rename, preserve the column and
   its values. Add required fields as nullable, backfill, then tighten constraints.
   Review defaults, foreign keys, dependent indexes and enum conversions.
3. Exercise the upgrade on a populated disposable database. Confirm existing
   rows survive and new writes satisfy the constraints. Cover the behavior in
   [backend tests](../../../docs/testing/backend.md). Use a disposable database
   for any rollback experiment.
4. Run `just backend-check`, `just backend-check-migrations` and `just backend-test`.
   The drift check compares the EF model with the snapshot. It cannot verify
   data preservation or rollback.
