<script setup lang="ts">
import { computed } from 'vue';

import type { CurrentUserResponse, GetQuestResponse } from '#lib/api/generated/index.js';

import { m } from '#lib/paraglide/messages.js';
import { getAvatarDataUri } from '#lib/utils/avatar.js';
import { formatSyncedAt } from '#lib/utils/formatters.js';
import { qrPath } from '#lib/utils/qrPath.js';
import { questCodeFor } from '#lib/utils/questCode.js';
const {
	user,
	quest = undefined,
	syncedAt = undefined
} = defineProps<{
	user: CurrentUserResponse;
	quest?: GetQuestResponse;
	syncedAt?: number;
}>();
const qr = computed(() => qrPath(questCodeFor(user.number)));
</script>

<template>
	<div class="panel mx-auto max-w-sm overflow-hidden text-center">
		<div class="flex items-center justify-between bg-primary px-4 py-3 text-primary-foreground">
			<strong class="font-display">{{ m.app_name() }}</strong>{{ m.quest_title() }}
		</div>
		<div class="flex flex-col items-center gap-2 px-4 py-2">
			<div class="flex max-w-full items-center gap-3">
				<img :src="getAvatarDataUri(user.avatarSeed)" alt="" class="size-11 rounded-full" /><strong
					class="wrap-anywhere"
					>@{{ user.username }}</strong
				>
			</div>
			<svg
				:viewBox="'0 0 ' + qr.size + ' ' + qr.size"
				role="img"
				:aria-label="m.quest_code_label({ username: user.username })"
				shape-rendering="crispEdges"
				class="w-full max-w-[clamp(10rem,calc(100dvh-39rem),16rem)] rounded-lg bg-white"
			>
				<path :d="qr.d" fill="#000" />
			</svg>
			<p class="hint">{{ m.user_number_label() }}</p>
			<strong class="text-headline tabular-nums">{{ user.number }}</strong>
			<p class="hint">{{ m.quest_code_hint() }}</p>
		</div>
		<dl v-if="quest" class="flex justify-around border-t border-dashed py-2">
			<div>
				<dt class="hint">{{ m.quest_summary_points() }}</dt>
				<dd class="text-section">{{ quest.points }}</dd>
			</div>
			<div v-if="quest.rank != null">
				<dt class="hint">{{ m.quest_summary_rank() }}</dt>
				<dd class="text-section">{{ quest.rank }}</dd>
			</div>
		</dl>
		<p v-if="syncedAt" class="hint pb-3">
			{{ m.stale_data_synced({ syncedLabel: formatSyncedAt(syncedAt) }) }}
		</p>
	</div>
</template>
