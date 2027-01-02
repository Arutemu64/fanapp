<script setup lang="ts">
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/vue-query';
import { computed, proxyRefs, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { ListQuestAwardsResponse, QuestAwardItemResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	cancelQuestAwardMutation,
	listQuestAwardsInfiniteOptions,
	listQuestAwardsQueryKey
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { pagination } from '#lib/api/pagination.js';
import { useMinuteClock } from '#lib/composables/useMinuteClock.js';
import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { formatRelativeTime } from '#lib/utils/formatters.js';

import QueryState from '../../components/QueryState.vue';
import AlertDialogModal from '../../components/ui/AlertDialogModal.vue';
import PagedList from '../PagedList.vue';
defineProps<{ showAwarder: boolean }>();
const { blocked, guard } = useOfflineWriteGate();
const client = useQueryClient();
const query = proxyRefs(
	useInfiniteQuery({
		...listQuestAwardsInfiniteOptions({ query: { limit: 20 } }),
		...pagination<ListQuestAwardsResponse>()
	})
);
const view = useQueryView(query, m.quest_tool_history_failed(), 'cached');
const awards = computed(() => query.data?.pages.flatMap((page) => page.awards) ?? []);
const now = useMinuteClock();
const selected = shallowRef<QuestAwardItemResponse>();
const { mutate, isPending } = useMutation({
	...cancelQuestAwardMutation(),
	onSuccess: () => toast.success(m.quest_tool_cancelled()),
	onError: (err) => toast.error(getApiErrorDetail(err) ?? m.quest_tool_cancel_failed()),
	onSettled: () => {
		selected.value = undefined;
		void client.invalidateQueries({ queryKey: listQuestAwardsQueryKey() });
	}
});
const confirm = guard((award: QuestAwardItemResponse) => {
	selected.value = award;
});
const cancel = guard(() => {
	if (selected.value) mutate({ path: { awardId: selected.value.id } });
});
</script>
<template>
	<QueryState :view="view">
		<p v-if="!awards.length" class="hint">{{ m.quest_tool_history_empty() }}</p>
		<PagedList v-else :query="query" :error-message="m.quest_tool_history_failed()">
			<li v-for="award in awards" :key="award.id" class="menu-row flex-wrap">
				<div class="min-w-32 flex-1">
					<strong
						>@{{ award.user.username }}
						<span :class="{ 'line-through': award.cancelledAt }"
							>+{{ m.quest_points({ count: award.amount }) }}</span
						></strong
					>
					<p>{{ award.message }}</p>
					<p class="hint">
						{{ formatRelativeTime(award.createdAt, now) }}
						<span v-if="showAwarder && award.awardedBy">{{
							m.quest_tool_awarded_by({ username: award.awardedBy.username })
						}}</span>
					</p>
				</div>
				<span v-if="award.cancelledAt" class="hint">{{ m.quest_tool_cancelled_badge() }}</span>
				<button
					v-else-if="award.canCancel"
					type="button"
					class="secondary"
					:aria-disabled="blocked"
					@click="confirm(award)"
				>
					{{ m.quest_tool_cancel() }}
				</button>
			</li>
		</PagedList>
	</QueryState>
	<AlertDialogModal
		v-if="selected"
		open
		:title="m.quest_tool_cancel_title()"
		@update:open="selected = undefined"
	>
		<template #description>{{
			m.quest_tool_cancel_description({
				username: selected.user.username,
				points: m.quest_points({ count: selected.amount })
			})
		}}</template>
		<template #actions
			><button type="button" class="action" :disabled="isPending" @click="cancel">
				{{ m.quest_tool_cancel_confirm() }}
			</button></template
		>
	</AlertDialogModal>
</template>
