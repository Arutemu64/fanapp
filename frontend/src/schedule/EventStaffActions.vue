<script setup lang="ts">
import { CircleX, Ellipsis, Eye, EyeOff, Play, Shuffle } from '@lucide/vue';
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { DialogRoot } from 'reka-ui';
import { computed, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	clearCurrentEventMutation,
	getScheduleQueryKey,
	setCurrentEventMutation,
	updateScheduleEventMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { m } from '#lib/paraglide/messages.js';

import DialogContent from '../components/ui/DialogContent.vue';
import ConfirmActionModal from './ConfirmActionModal.vue';
import MoveEventModal from './MoveEventModal.vue';

const props = defineProps<{
	event: ScheduleEventWithSubscription;
	isSkipped: boolean;
}>();

const optimisticSkipped = defineModel<boolean | null>('optimisticSkipped', { default: null });

const queryClient = useQueryClient();
const offlineGate = useOfflineWriteGate();

const currentActionLabel = computed(() =>
	props.event.is_current ? m.event_staff_unmark() : m.event_staff_mark_current()
);
const skipActionLabel = computed(() =>
	props.isSkipped ? m.event_staff_restore() : m.event_staff_skip()
);

const actionsOpen = shallowRef(false);
const moveModal = shallowRef(false);

interface ConfirmConfig {
	title: string;
	message: string;
	confirmLabel: string;
	color: 'primary' | 'red';
	notifyTone: 'warning' | 'muted';
	run: () => void;
}
const confirmOpen = shallowRef(false);
const confirmConfig = shallowRef<ConfirmConfig | null>(null);

function reloadSchedule() {
	void queryClient.invalidateQueries({ queryKey: getScheduleQueryKey() });
}

const markCurrentMutation = useMutation({
	...setCurrentEventMutation(),
	onSuccess: reloadSchedule
});
const unmarkCurrentMutation = useMutation({
	...clearCurrentEventMutation(),
	onSuccess: reloadSchedule
});
const skipMutation = useMutation({
	...updateScheduleEventMutation(),
	onSettled: reloadSchedule
});

const isCurrentTogglePending = computed(
	() => markCurrentMutation.isPending.value || unmarkCurrentMutation.isPending.value
);

function showError(error: unknown) {
	toast.error(getApiErrorDetail(error) ?? m.toast_action_failed());
}

function handleMarkCurrent() {
	markCurrentMutation.mutate(
		{ body: { eventId: props.event.id } },
		{
			onSuccess: () => toast.success(m.event_marked_current_toast()),
			onError: showError
		}
	);
}

function handleUnmarkCurrent() {
	unmarkCurrentMutation.mutate(
		{},
		{
			onSuccess: () => toast.success(m.event_unmarked_toast()),
			onError: showError
		}
	);
}

function handleSkip(skip: boolean) {
	optimisticSkipped.value = skip;
	skipMutation.mutate(
		{ path: { eventId: props.event.id }, body: { isSkipped: skip } },
		{
			onSuccess: () => {
				toast.success(skip ? m.event_skipped_toast() : m.event_restored_toast());
			},
			onError: (error) => {
				optimisticSkipped.value = null;
				showError(error);
			}
		}
	);
}

function askToggleCurrent() {
	confirmConfig.value = props.event.is_current
		? {
				title: m.event_staff_unmark(),
				message: m.event_unmark_confirm(),
				confirmLabel: m.event_unmark_confirm_action(),
				color: 'primary',
				notifyTone: 'muted',
				run: handleUnmarkCurrent
			}
		: {
				title: m.event_staff_mark_current(),
				message: m.event_mark_current_confirm({ title: props.event.title }),
				confirmLabel: m.event_mark_current_confirm_action(),
				color: 'primary',
				notifyTone: 'warning',
				run: handleMarkCurrent
			};
	confirmOpen.value = true;
}

function askToggleSkip() {
	confirmConfig.value = props.isSkipped
		? {
				title: m.event_restore_title(),
				message: m.event_restore_confirm({ title: props.event.title }),
				confirmLabel: m.event_staff_restore(),
				color: 'primary',
				notifyTone: 'muted',
				run: () => handleSkip(false)
			}
		: {
				title: m.event_skip_title(),
				message: m.event_skip_confirm({ title: props.event.title }),
				confirmLabel: m.event_staff_skip(),
				color: 'red',
				notifyTone: 'warning',
				run: () => handleSkip(true)
			};
	confirmOpen.value = true;
}

function runFromSheet(action: () => void) {
	actionsOpen.value = false;
	action();
}

const openActions = offlineGate.guard(() => {
	actionsOpen.value = true;
});
const onToggleCurrent = offlineGate.guard(() => runFromSheet(askToggleCurrent));
const onOpenMove = offlineGate.guard(() =>
	runFromSheet(() => {
		moveModal.value = true;
	})
);
const onToggleSkip = offlineGate.guard(() => runFromSheet(askToggleSkip));
</script>

<template>
	<button
		type="button"
		:aria-disabled="offlineGate.blocked.value || undefined"
		:aria-label="m.event_manage()"
		aria-haspopup="dialog"
		class="flex size-11 items-center justify-center rounded-lg text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none aria-disabled:cursor-not-allowed aria-disabled:opacity-40"
		@click="openActions"
	>
		<Ellipsis class="size-5" aria-hidden="true" />
	</button>

	<DialogRoot v-if="actionsOpen" v-model:open="actionsOpen">
		<DialogContent :title="event.title" :description="m.event_manage_hint()">
			<p class="hint mb-2">{{ m.event_manage_hint() }}</p>
			<div class="flex flex-col gap-1">
				<button
					v-if="event.is_current || !isSkipped"
					type="button"
					class="flex min-h-11 items-center gap-2.5 rounded-xl px-3 text-left font-medium hover:bg-accent disabled:opacity-55 aria-disabled:cursor-not-allowed aria-disabled:opacity-40"
					:disabled="isCurrentTogglePending"
					:aria-disabled="offlineGate.blocked.value || undefined"
					@click="onToggleCurrent"
				>
					<CircleX v-if="event.is_current" class="size-5 shrink-0" aria-hidden="true" />
					<Play v-else class="size-5 shrink-0" aria-hidden="true" />
					{{ currentActionLabel }}
				</button>

				<button
					type="button"
					class="flex min-h-11 items-center gap-2.5 rounded-xl px-3 text-left font-medium hover:bg-accent aria-disabled:cursor-not-allowed aria-disabled:opacity-40"
					:aria-disabled="offlineGate.blocked.value || undefined"
					@click="onOpenMove"
				>
					<Shuffle class="size-5 shrink-0" aria-hidden="true" />
					{{ m.event_move_action() }}
				</button>

				<button
					type="button"
					class="flex min-h-11 items-center gap-2.5 rounded-xl px-3 text-left font-medium hover:bg-accent disabled:opacity-55 aria-disabled:cursor-not-allowed aria-disabled:opacity-40"
					:class="{ 'text-destructive hover:text-destructive': !isSkipped }"
					:disabled="skipMutation.isPending.value"
					:aria-disabled="offlineGate.blocked.value || undefined"
					@click="onToggleSkip"
				>
					<Eye v-if="isSkipped" class="size-5 shrink-0" aria-hidden="true" />
					<EyeOff v-else class="size-5 shrink-0" aria-hidden="true" />
					{{ skipActionLabel }}
				</button>
			</div>
		</DialogContent>
	</DialogRoot>

	<MoveEventModal v-if="moveModal" v-model:open="moveModal" :event="event" />

	<ConfirmActionModal
		v-if="confirmOpen && confirmConfig"
		v-model:open="confirmOpen"
		:title="confirmConfig.title"
		:message="confirmConfig.message"
		:confirm-label="confirmConfig.confirmLabel"
		:confirm-color="confirmConfig.color"
		:notify-tone="confirmConfig.notifyTone"
		@confirm="confirmConfig.run()"
	/>
</template>
