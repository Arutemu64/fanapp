# Venue connectivity

[Offline guide](../offline.md) · [All tasks](../README.md)

## The network we design for

The attendees are in Russia, where mobile internet is routinely cut by region in 2025–2026, most often in the evening and overnight and sometimes for more than a day. During a cut either everything is gone or only a whitelist of approved services keeps working ([Mediazona, Jan 2026](https://en.zona.media/article/2026/01/05/internet); [Mediazona, Apr 2026](https://en.zona.media/article/2026/04/07/russian_internet_censorship_2026), which counts 51–61 regions cut per day and notes that whitelists themselves have failed). Wired broadband and Wi-Fi keep working, so people hop between Wi-Fi spots. Getting this app onto a whitelist isn't a realistic plan: inclusion needs a petition from a federal agency, Russian hosting, and there are no formal criteria ([Право.ру](https://pravo.ru/story/263280/), [iXBT](https://www.ixbt.com/news/2026/04/27/belye-spiski-ne-rezinovye-v-mincifry-objasnili-kak-popast-v-perechen-vebresursov-dostupnyh-pri-otkljuchenii-interneta.html)). Whether Web Push (FCM/APNs) gets through during a cut is disputed and unverified ([Новая газета Европа](https://novayagazeta.eu/articles/2026/03/28/push-ne-proidet), [Хабр](https://habr.com/ru/news/1049512/comments/)), so neither push nor the SSE stream is relied on during one.

What follows from that:

- **The radio stays "connected" while traffic is blocked**, so `navigator.onLine` reads true on a dead network. The active probe is load-bearing.
- **A blocked request may hang rather than fail fast.** The reports don't describe the failure mode, so this is an inference; the request deadline covers it either way.
- **Offline is the normal state for hours**, not an alarm. Notices stay quiet until the data is old ([stale notices](persistence.md#stale-notices-quiet-first-loud-with-age)).
- **Short Wi-Fi windows are when everything must sync**: the warm-up and the write queue both fire on every recovery and on return to the app.
- **The biggest win is outside the code**: venue Wi-Fi, and signs telling people to open the app on Wi-Fi before they go out.
