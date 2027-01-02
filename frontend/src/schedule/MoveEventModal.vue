<script setup lang="ts">
import { BellRing } from '@lucide/vue';
import { useMutation, useQuery, useQueryClient } from '@tanstack/vue-query';
import { DialogRoot } from 'reka-ui';
import { computed, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { ScheduleEventFullResponse } from '#lib/types/schedule.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getScheduleOptions,
	getScheduleQueryKey,
	updateScheduleEventMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { blockTitleByEventId } from '#lib/utils/scheduleData.js';
import { createSearchIndex } from '#lib/utils/search.js';

import RichMessage from '../components/RichMessage.vue';
import SearchInput from '../components/SearchInput.vue';
import DialogContent from '../components/ui/DialogContent.vue';

const props = defineProps<{
	event: ScheduleEventFullResponse;
}>();

const open = defineModel<boolean>('open', { default: false });

const queryClient = useQueryClient();
const { data: scheduleData } = useQuery(getScheduleOptions());
const schedule = computed(() => scheduleData.value?.entries ?? []);

const moveMutation = useMutation({
	...updateScheduleEventMutation(),
	onSuccess: () => void queryClient.invalidateQueries({ queryKey: getScheduleQueryKey() })
});

const query = shallowRef('');
const target = shallowRef<{ afterId: string | null } | null>(null);
const formError = shallowRef('');
const isSubmitting = computed(() => moveMutation.isPending.value);

const searchIndex = computed(() => {
	const entries = schedule.value;
	const blockTitles = blockTitleByEventId(entries);
	return createSearchIndex(entries, (entry) => {
		if (entry.type === 'block_start') return [entry.title];
		return [entry.number, entry.title, blockTitles.get(entry.id), entry.nominationTitle];
	});
});

const filtered = computed(() => searchIndex.value.filter(query.value));

const rowClass =
	'w-full cursor-pointer px-3 py-2.5 text-left text-body transition-colors hover:bg-primary/10 focus:outline-none focus-visible:bg-primary/10 focus-visible:ring-2 focus-visible:ring-primary sm:py-3';

function handleSelect(afterId: string | null) {
	target.value = target.value?.afterId === afterId ? null : { afterId };
}

function handleSubmit() {
	if (!target.value || isSubmitting.value) return;
	formError.value = '';
	moveMutation.mutate(
		{ path: { eventId: props.event.id }, body: { placeAfterEntryId: target.value.afterId } },
		{
			onSuccess: () => {
				toast.success(m.event_moved_toast());
				open.value = false;
				target.value = null;
				query.value = '';
			},
			onError: (error) => {
				formError.value = getApiErrorDetail(error) ?? m.event_move_failed();
			}
		}
	);
}
</script>

<template>
	<DialogRoot v-model:open="open">
		<DialogContent
			:title="m.event_move_title()"
			:description="m.event_move_choose({ title: event.title })"
		>
			<div class="flex flex-col gap-4">
				<p v-if="formError" role="alert" class="text-sm text-destructive">{{ formError }}</p>

				<p class="text-body">
					<RichMessage :parts="m.event_move_choose.parts({ title: event.title })">
						<template #strong="{ text }">
							<strong class="text-foreground">{{ text }}</strong>
						</template>
						<template #eventName="{ text }">
							<strong class="text-primary">{{ text }}</strong>
						</template>
					</RichMessage>
				</p>

				<div
					class="flex items-start gap-2.5 rounded-xl border border-warning/30 bg-warning/10 p-3 text-sm text-warning"
				>
					<BellRing class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
					<p>{{ m.confirm_notify_push_warning() }}</p>
				</div>

				<SearchInput
					v-model="query"
					name="schedule_move_search"
					:label="m.event_move_search_label()"
					:placeholder="m.event_move_search_placeholder()"
					@update:model-value="formError = ''"
				/>

				<div class="max-h-48 overflow-y-auto rounded-lg border border-border sm:max-h-60">
					<button
						v-if="!query"
						type="button"
						class="bg-muted/60"
						:class="[rowClass, target?.afterId === null && 'bg-primary/20']"
						@click="handleSelect(null)"
					>
						<span class="font-semibold text-foreground">{{
							m.event_move_to_schedule_start()
						}}</span>
					</button>
					<template v-if="filtered.length > 0">
						<button
							v-for="entry in filtered"
							:key="entry.id"
							type="button"
							:class="[
								rowClass,
								entry.type === 'block_start' && 'bg-muted/60',
								target?.afterId === entry.id && 'bg-primary/20'
							]"
							@click="handleSelect(entry.id)"
						>
							<template v-if="entry.type === 'block_start'">
								<span class="text-muted-foreground">{{ m.event_move_to_block_start() }} </span>
								<span class="font-semibold text-foreground">{{ entry.title }}</span>
							</template>
							<template v-else-if="entry.number !== null">
								<span class="font-medium text-foreground">№{{ entry.number }}</span>
								<span class="text-muted-foreground"> — {{ entry.title }}</span>
							</template>
							<span v-else class="font-medium text-foreground">{{ entry.title }}</span>
						</button>
					</template>
					<div v-else class="px-3 py-4 text-center text-body text-muted-foreground sm:py-5">
						{{ m.event_move_no_matches() }}
					</div>
				</div>

				<div class="flex justify-end gap-2">
					<button type="button" class="secondary" :disabled="isSubmitting" @click="open = false">
						{{ m.common_cancel() }}
					</button>
					<button
						type="button"
						class="action"
						:disabled="!target || isSubmitting"
						@click="handleSubmit"
					>
						{{ isSubmitting ? m.event_moving() : m.event_move_action() }}
					</button>
				</div>
			</div>
		</DialogContent>
	</DialogRoot>
</template>
