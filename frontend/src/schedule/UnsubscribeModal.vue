<script setup lang="ts">
import { Bell } from '@lucide/vue';
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import { handOffWhenQueued } from '#lib/api/useQueuedWrite.js';
import { cancelQueuedSubscribe, queuedUnsubscribeOptions } from '#lib/api/writeQueue.js';
import { m } from '#lib/paraglide/messages.js';

import RichMessage from '../components/RichMessage.vue';
import AlertDialogModal from '../components/ui/AlertDialogModal.vue';

const props = defineProps<{
	event: ScheduleEventWithSubscription;
}>();

const open = defineModel<boolean>('open', { default: false });

const queryClient = useQueryClient();
const formError = shallowRef('');

const unsubscribeMutation = useMutation(queuedUnsubscribeOptions(props.event.id));
handOffWhenQueued(unsubscribeMutation, () => {
	toast.info(m.unsubscribe_queued());
	open.value = false;
});

function handleUnsubscribe() {
	if (!props.event.user_subscription) {
		open.value = false;
		return;
	}

	if (props.event.user_subscription.id === null) {
		if (cancelQueuedSubscribe(queryClient, props.event.id)) {
			toast.success(m.unsubscribe_done());
			open.value = false;
		} else {
			formError.value = m.subscribe_still_sending();
		}
		return;
	}

	formError.value = '';
	unsubscribeMutation.mutate(
		{ path: { subscriptionId: props.event.user_subscription.id } },
		{
			onSuccess: () => {
				toast.success(m.unsubscribe_done());
				open.value = false;
			},
			onError: (error) => {
				formError.value = getApiErrorDetail(error) ?? m.unsubscribe_failed();
			}
		}
	);
}
</script>

<template>
	<AlertDialogModal v-model:open="open" :title="m.unsubscribe_title()" :icon="Bell">
		<template #description>
			<RichMessage :parts="m.unsubscribe_confirm.parts({ title: event.title })">
				<template #eventName="{ text }">
					<strong class="text-foreground">{{ text }}</strong>
				</template>
			</RichMessage>
		</template>

		<p v-if="formError" role="alert" class="text-sm text-destructive">{{ formError }}</p>

		<template #actions>
			<button
				type="button"
				class="action bg-destructive text-white hover:bg-destructive/90"
				:disabled="unsubscribeMutation.isPending.value"
				@click="handleUnsubscribe"
			>
				{{ m.common_unsubscribe() }}
			</button>
		</template>
	</AlertDialogModal>
</template>
