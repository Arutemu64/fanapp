# Notification delivery measurements

The 26 December 2026 review compared `64a9100a` with destination filtering.
See [notification delivery](../backend/jobs.md#notification-delivery) for
current behavior.

## Filtering inactive destinations

The test ran a broadcast and a stage update concurrently for 1,500 visitors on
PostgreSQL with fake providers. Each message had 150 eligible Telegram
recipients, 100 VK recipients and 50 push subscriptions. Both versions
created 3,000 inbox items and completed 600 external sends. The original
created 6,100 delivery rows and skipped 5,500. Filtering destinations before
insertion reduced that to 600 rows. The savings depend on how many visitors
enable each channel.

## Open measurements

Use a broadcast and stage change together. Record time to first inbox update,
oldest due send per channel, unknown outcomes and cancellation delay.
Fake providers cannot measure device delivery.

Before adding workers, check aggregate sending rates across processes.
[Telegram limits](https://core.telegram.org/bots/faq#my-bot-is-hitting-limits-how-do-i-avoid-this)
apply per bot and chat. VK's [random_id](https://github.com/VKCOM/vk-api-schema/blob/333481bd082ad747d4873ef4a77f9247097eeef0/messages/methods.json#L2247-L2265)
has no documented deduplication lifetime. For Web Push, check that expired
alerts never enter a retry, since a [zero TTL](https://www.rfc-editor.org/rfc/rfc8030.html#section-5.2)
still allows immediate delivery.
