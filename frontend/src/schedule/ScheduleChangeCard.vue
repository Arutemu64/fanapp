<script setup lang="ts">
import { Undo2 } from '@lucide/vue';
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { computed } from 'vue';
import { toast } from 'vue-sonner';

import type {
	ScheduleChangeEntryResponse,
	ScheduleChangeFullResponse,
	ScheduleChangeType
} from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getScheduleQueryKey,
	listScheduleChangesQueryKey,
	undoScheduleChangeMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { m } from '#lib/paraglide/messages.js';

const props = defineProps<{
	change: ScheduleChangeFullResponse;
}>();

const queryClient = useQueryClient();
const offlineGate = useOfflineWriteGate();

const undoMutation = useMutation({
	...undoScheduleChangeMutation(),
	onSuccess: () => {
		toast.success(m.schedule_change_reverted());
		void queryClient.invalidateQueries({ queryKey: getScheduleQueryKey() });
		return queryClient.invalidateQueries({ queryKey: listScheduleChangesQueryKey() });
	}
});

const handleUndo = offlineGate.guard(() => {
	undoMutation.mutate(
		{ path: { scheduleChangeId: props.change.id } },
		{
			onError: (error) => {
				toast.error(getApiErrorDetail(error) ?? m.schedule_change_revert_failed());
			}
		}
	);
});

const changeTypeLabels: Record<ScheduleChangeType, () => string> = {
	set_as_current: m.change_type_set_as_current,
	moved: m.change_type_moved,
	skipped: m.schedule_status_skipped,
	unskipped: m.change_type_unskipped
};

const changeTypeBadgeClasses: Record<ScheduleChangeType, string> = {
	set_as_current: 'border-success/30 bg-success/10 text-success',
	moved: 'border-info/30 bg-info/10 text-info',
	skipped: 'border-warning/30 bg-warning/10 text-warning',
	unskipped: 'border-border bg-muted text-muted-foreground'
};

const relatedLabel = computed(() => {
	if (props.change.type !== 'moved') return m.change_related_event();
	if (props.change.relatedEntry?.type === 'block_start') return m.change_was_block_start();
	return m.change_was_after();
});

function formatEvent(event: ScheduleChangeEntryResponse | null | undefined): string {
	if (!event) return '';
	if (event.number === null) return event.title;
	return `#${event.number} ${event.title}`;
}
</script>

<template>
	<article class="panel w-full p-4">
		<div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
			<div class="flex-1">
				<div class="mb-2 flex flex-wrap items-center gap-2">
					<span
						class="inline-flex items-center rounded-full border px-2.5 py-0.5 text-sm font-medium"
						:class="changeTypeBadgeClasses[change.type]"
					>
						{{ changeTypeLabels[change.type]() }}
					</span>
					<span
						v-if="change.nextEventChanged"
						class="inline-flex items-center rounded-full bg-destructive px-2.5 py-0.5 text-sm font-medium text-white"
					>
						{{ m.change_announcement() }}
					</span>
				</div>

				<div class="flex flex-col gap-1 text-sm">
					<p v-if="change.changedEvent">
						<span class="font-bold text-muted-foreground">{{ m.change_event_label() }}</span>
						<span class="ml-1 text-foreground">{{ formatEvent(change.changedEvent) }}</span>
					</p>

					<p v-if="change.relatedEntry">
						<span class="font-bold text-muted-foreground">{{ relatedLabel }}</span>
						<span class="ml-1 text-foreground">{{ formatEvent(change.relatedEntry) }}</span>
					</p>

					<p v-if="change.origin === 'fest_engine'">
						<span class="font-bold text-muted-foreground">{{ m.change_source_label() }}</span>
						<span class="ml-1 text-foreground">{{ m.change_fest_engine() }}</span>
					</p>
					<p v-else-if="change.user">
						<span class="font-bold text-muted-foreground">{{ m.change_user_label() }}</span>
						<span class="ml-1 text-foreground">{{ change.user.username }}</span>
					</p>

					<p v-if="change.mailingId">
						<span class="font-bold text-muted-foreground">{{ m.change_mailing_id_label() }}</span>
						<span class="ml-1 text-foreground">{{ change.mailingId }}</span>
					</p>
				</div>
			</div>

			<div class="flex items-center gap-2 sm:shrink-0">
				<span class="text-xs text-muted-foreground">ID: {{ change.id }}</span>
				<button
					type="button"
					class="secondary min-h-10 px-3 text-sm aria-disabled:cursor-not-allowed aria-disabled:opacity-55"
					:disabled="undoMutation.isPending.value"
					:aria-disabled="offlineGate.blocked.value || undefined"
					@click="handleUndo"
				>
					<Undo2 class="size-4" aria-hidden="true" />
					{{ m.common_revert() }}
				</button>
			</div>
		</div>
	</article>
</template>
