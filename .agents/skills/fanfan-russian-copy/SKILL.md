---
name: fanfan-russian-copy
description: Write or review Fanapp's Russian interface, notification, and email text. Use for message placement, plurals, ё, and copy checks.
---

# FAN FAN Russian copy — mechanics

Every user-facing string is Russian; code comments and docstrings are English.
That much is in AGENTS.md.

**Voice, register and terminology live in [`.agents/redpolitika.md`](../../../.agents/redpolitika.md)** —
the «ты» register, the gender-agreement trap in past-tense forms, the glossary
(Программа / Выступление / Голосование / …), the tone (`clear, lively,
calm-under-load`), the no-exclamation-by-default and always-ё rules, and the
naming `ФАН ФАН`. The vendored `ux-copy` and `redaktura` skills read that file
automatically before writing or editing copy; load `ux-copy` for interface
strings. Update `redpolitika.md` (via the `redpolitika` skill) when the voice or
glossary changes — not this file.

This skill covers only the repo mechanics those skills can't know:

- **Frontend copy lives in `frontend/messages/ru.json`**, used as `m.key()` from
  `#lib/paraglide/messages.js` (Paraglide JS, ADR-0027). Edit the JSON, not a
  string literal in a component.

- **Plurals need all three forms** — 1 / 2–4 / 5+ (`минута` / `минуты` / `минут`,
  `выступление` / `выступления` / `выступлений`). A bare `+ ' мин.'` is a bug
  waiting for the number 2. Frontend: a plural message in `frontend/messages/ru.json`
  (`declarations` + `plural` selector; copy `votes_count`).
  Backend: `NotificationFormatting.Pluralize(count, one, few, many)` in
  `backend/FanFan.Api/Features/Notifications/NotificationFormatting.cs` (or
  `CodeDelivery.PluralizeMinutes` in `backend/FanFan.Api/Features/Auth/CodeDelivery.cs`).
- **Ё is written always** (`ещё`, `её`, `всё`, `учёт`) — see `redpolitika.md`.
- **Use the typographic dash** `—`, not a hyphen, in prose, and bind it to the
  word before with a non-breaking space so a wrapped line never opens with a
  dash: `&nbsp;—` in markup and attribute strings, `\u00A0—` in a JS string
  (never a literal U+00A0, which is invisible in review).
- **Each auth email has plain-text and HTML halves** (`BuildPlainTextBody` and
  `BuildHtmlBody` in `backend/FanFan.Api/Features/Auth/CodeDelivery.cs`). Change
  the copy in both, or the two halves of one message disagree, and verify the
  rendered output.
- **Copy-tells scan.** Russian AI-copywriting tells (marketing-speak and
  «не просто X — это Y»). Every hit is a lead to read, not a verdict, and a clean
  run prints nothing. Run from the repo root:
  ```sh
  grep -rniE 'не просто .{1,40}[—–-] *это|попрощайтесь с|забудьте о том|представьте себе мир|молниеносн|бесшовн|безупречн|революционн|беспрецедентн|раскройте (весь )?потенциал|на новый уровень|в считанные секунды' frontend/messages/ru.json backend/FanFan.Api/Features/Auth/CodeDelivery.cs backend/FanFan.Api/Features/Notifications/
  ```
  `antislop-copywriting` covers the English-shaped patterns (rule of three,
  signposting, chatbot closers) that also show up in translated copy.
