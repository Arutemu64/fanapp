<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';
import { DialogRoot, RadioGroupItem, RadioGroupRoot } from 'reka-ui';
import { shallowRef } from 'vue';
import { RouterLink } from 'vue-router';
import { toast } from 'vue-sonner';

import type { ScheduleEventFullResponse } from '#lib/types/schedule.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import { handOffWhenQueued } from '#lib/api/useQueuedWrite.js';
import { queuedSubscribeOptions } from '#lib/api/writeQueue.js';
import { m } from '#lib/paraglide/messages.js';

import RichMessage from '../components/RichMessage.vue';
import DialogContent from '../components/ui/DialogContent.vue';

const props = defineProps<{
	event: ScheduleEventFullResponse;
}>();

const open = defineModel<boolean>('open', { default: false });

const LEAD_MINUTE_OPTIONS = [10, 15, 30, 60];
const leadMinutes = shallowRef(15);
const formError = shallowRef('');

const subscribeMutation = useMutation(queuedSubscribeOptions(props.event.id));
handOffWhenQueued(subscribeMutation, () => {
	toast.info(m.subscribe_queued());
	open.value = false;
});

function setLeadMinutes(value: unknown) {
	if (typeof value !== 'string' || value === '') return;
	leadMinutes.value = Number(value);
	formError.value = '';
}

function handleSubmit() {
	formError.value = '';
	subscribeMutation.mutate(
		{ body: { eventId: props.event.id, leadMinutes: leadMinutes.value } },
		{
			onSuccess: () => {
				toast.success(m.subscribe_done());
				open.value = false;
			},
			onError: (error) => {
				formError.value = getApiErrorDetail(error) ?? m.subscribe_failed();
			}
		}
	);
}
</script>

<template>
	<DialogRoot v-model:open="open">
		<DialogContent
			:title="m.subscribe_title()"
			:description="m.subscribe_intro({ title: event.title })"
		>
			<div class="flex flex-col gap-3">
				<p v-if="formError" role="alert" class="text-sm text-destructive">{{ formError }}</p>

				<p class="text-sm leading-relaxed text-muted-foreground">
					<RichMessage :parts="m.subscribe_intro.parts({ title: event.title })">
						<template #eventName="{ text }">
							<strong class="text-foreground">{{ text }}</strong>
						</template>
					</RichMessage>
				</p>

				<div class="flex flex-col gap-2">
					<RadioGroupRoot
						:model-value="String(leadMinutes)"
						:aria-label="m.subscribe_lead_label()"
						class="grid grid-cols-4 gap-1 rounded-xl border bg-card p-1"
						@update:model-value="setLeadMinutes"
					>
						<RadioGroupItem
							v-for="minutes in LEAD_MINUTE_OPTIONS"
							:key="minutes"
							:value="String(minutes)"
							class="min-h-11 rounded-lg px-2 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none data-[state=checked]:bg-primary/12 data-[state=checked]:font-semibold data-[state=checked]:text-primary-800 data-[state=unchecked]:text-muted-foreground data-[state=unchecked]:hover:bg-accent dark:data-[state=checked]:bg-primary/20 dark:data-[state=checked]:text-primary-300"
						>
							{{ m.subscribe_lead_option({ count: minutes }) }}
						</RadioGroupItem>
					</RadioGroupRoot>
					<p class="text-sm leading-relaxed text-muted-foreground">
						{{ m.subscribe_estimate_note() }}
					</p>
				</div>

				<p class="text-sm leading-relaxed text-muted-foreground">
					<RichMessage :parts="m.subscribe_hint.parts()">
						<template #link="{ text }">
							<RouterLink
								to="/profile/notifications"
								class="font-medium text-primary hover:underline"
							>
								{{ text }}
							</RouterLink>
						</template>
					</RichMessage>
				</p>

				<div class="mt-1 flex justify-end gap-2">
					<button type="button" class="secondary" @click="open = false">
						{{ m.common_cancel() }}
					</button>
					<button
						type="button"
						class="action"
						:disabled="subscribeMutation.isPending.value"
						@click="handleSubmit"
					>
						{{ m.common_subscribe() }}
					</button>
				</div>
			</div>
		</DialogContent>
	</DialogRoot>
</template>
