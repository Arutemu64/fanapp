<script setup lang="ts">
import { ScanLine } from '@lucide/vue';
import { useQuery, useQueryClient } from '@tanstack/vue-query';
import { useFocus } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { DialogRoot } from 'reka-ui';
import { computed, defineAsyncComponent, shallowRef, useTemplateRef } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorCode, gotNoApiAnswer } from '#lib/api/errors.js';
import {
	findQuestPlayersOptions,
	getQuestPlayerOptions
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useSearchInput } from '#lib/composables/useSearchInput.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { parseQuestCode } from '#lib/utils/questCode.js';

import type { AwardTarget } from './awardTarget.js';

import SearchInput from '../../components/SearchInput.vue';
import DialogContent from '../../components/ui/DialogContent.vue';
const props = defineProps<{ returned: boolean }>();
const emit = defineEmits<{ pick: [player: AwardTarget] }>();
const BarcodeScanner = defineAsyncComponent(() => import('../../components/BarcodeScanner.vue'));
const { reachable } = storeToRefs(useSessionStore());
const client = useQueryClient();
const scanner = shallowRef(false);
const busy = shallowRef(false);
useFocus(useTemplateRef('scan'), { initialValue: props.returned });
const q = shallowRef('');
const { search } = useSearchInput(
	() => q.value,
	(term) => (q.value = term.trim())
);
const { data, isError, isPending } = useQuery(
	computed(() => ({
		...findQuestPlayersOptions({ query: { q: q.value } }),
		enabled: reachable.value && !!q.value
	}))
);
async function detect(text: string) {
	scanner.value = false;
	const number = parseQuestCode(text);
	if (number === null) {
		toast.error(m.quest_tool_invalid_code());
		return;
	}
	const unverified = { number, unverified: true } as const;
	if (!reachable.value) {
		emit('pick', unverified);
		return;
	}
	busy.value = true;
	try {
		const player = await client.query({
			...getQuestPlayerOptions({ path: { number } }),
			staleTime: 0,
			retry: false,
			networkMode: 'always'
		});
		emit('pick', player);
	} catch (error) {
		if (gotNoApiAnswer(error)) emit('pick', unverified);
		else
			toast.error(
				getApiErrorCode(error) === 'USER_NOT_FOUND'
					? m.quest_tool_player_not_found()
					: m.quest_tool_search_failed()
			);
	} finally {
		busy.value = false;
	}
}
</script>
<template>
	<button ref="scan" type="button" class="action" :disabled="busy" @click="scanner = true">
		<ScanLine aria-hidden="true" />{{ m.quest_tool_scan() }}
	</button>
	<DialogRoot v-model:open="scanner">
		<DialogContent
			:title="m.quest_tool_scan_title()"
			:description="m.quest_tool_scan_description()"
		>
			<BarcodeScanner v-if="scanner" :formats="['QRCode']" @detect="detect" />
		</DialogContent>
	</DialogRoot>
	<template v-if="reachable">
		<p>{{ m.quest_tool_search_label() }}</p>
		<SearchInput
			v-model="search"
			:label="m.quest_tool_search_label()"
			:placeholder="m.quest_tool_search_placeholder()"
		/>
		<template v-if="q && q === search.trim()">
			<p v-if="isError" role="alert">{{ m.quest_tool_search_failed() }}</p>
			<p v-else-if="isPending" role="status">{{ m.common_loading() }}</p>
			<p v-else-if="!data?.players.length" role="status">{{ m.quest_tool_search_empty() }}</p>
			<div v-else class="panel divide-y">
				<p class="sr-only" role="status">
					{{ m.quest_tool_search_found({ count: data.players.length }) }}
				</p>
				<button
					v-for="player in data.players"
					:key="player.id"
					type="button"
					class="menu-row justify-between"
					:disabled="busy"
					@click="emit('pick', player)"
				>
					@{{ player.username }}
					<span class="hint">{{ m.quest_points({ count: player.points }) }}</span>
				</button>
			</div>
		</template>
	</template>
</template>
