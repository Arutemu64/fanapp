<script setup lang="ts">
import { Ban, Bell, BellRing, Clock, CloudOff, Hourglass } from '@lucide/vue';
import { computed, shallowRef, watch } from 'vue';
import { toast } from 'vue-sonner';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';
import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

import { m } from '#lib/paraglide/messages.js';
import { formatDuration, formatEventNumber, formatUntil } from '#lib/utils/formatters.js';
import { canManageSchedule } from '#lib/utils/permissions.js';

import NumberBadge from '../components/NumberBadge.vue';
import EventStaffActions from './EventStaffActions.vue';
import SubscribeModal from './SubscribeModal.vue';
import UnsubscribeModal from './UnsubscribeModal.vue';

const {
	event,
	currentEvent,
	user,
	secondsAhead = null,
	variant = 'default'
} = defineProps<{
	event: ScheduleEventWithSubscription;
	currentEvent: ScheduleEventWithSubscription | null;
	user: CurrentUserResponse | null | undefined;
	secondsAhead?: number | null;
	variant?: 'default' | 'interlude';
}>();

const subscribeModal = shallowRef(false);
const unsubscribeModal = shallowRef(false);

const eventNumber = computed(() => formatEventNumber(event.number));

const optimisticSkipped = shallowRef<boolean | null>(null);
const isSkipped = computed(() => optimisticSkipped.value ?? event.isSkipped);

watch(
	() => event.isSkipped,
	(next) => {
		if (optimisticSkipped.value !== null && next === optimisticSkipped.value) {
			optimisticSkipped.value = null;
		}
	}
);

function aheadOf(value: number | null, currentValue: number | null): number | null {
	if (value === null || currentValue === null) return null;
	const diff = value - currentValue;
	return diff >= 0 ? diff : null;
}

const actsAhead = computed(() =>
	currentEvent ? aheadOf(event.position, currentEvent.position) : null
);

const untilLabel = computed(() => {
	if (actsAhead.value === null || actsAhead.value <= 0) return null;
	return formatUntil(actsAhead.value, secondsAhead ?? 0);
});

function handleSubscribe() {
	if (!user) {
		toast.error(m.event_subscribe_login_required());
		return;
	}
	subscribeModal.value = true;
}

function handleUnsubscribe() {
	unsubscribeModal.value = true;
}
</script>

<template>
	<div
		class="flex items-start gap-3 px-3 py-4 transition-colors sm:px-4"
		:class="[event.is_current && 'bg-success/10', isSkipped && !event.is_current && 'bg-muted/50']"
	>
		<template v-if="variant === 'default'">
			<NumberBadge
				v-if="eventNumber !== null"
				:number="eventNumber"
				:highlighted="event.is_current"
			/>
			<div v-else class="w-12 shrink-0" aria-hidden="true" />
		</template>

		<div class="min-w-0 flex-1">
			<div class="flex items-start gap-2">
				<div class="min-w-0 flex-1">
					<h3
						class="text-base leading-snug font-semibold wrap-anywhere text-foreground"
						:class="{ 'line-through': isSkipped }"
					>
						{{ event.title }}
					</h3>

					<span
						v-if="untilLabel"
						class="mt-1 flex items-start gap-1.5 text-base leading-snug font-semibold text-foreground"
					>
						<Hourglass class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
						{{ untilLabel }}
					</span>

					<div
						v-if="event.is_current || isSkipped"
						class="mt-1.5 flex flex-wrap items-center gap-1.5"
					>
						<span
							v-if="event.is_current"
							class="inline-flex items-center gap-1.5 rounded-full border border-success/30 bg-success/10 px-2 py-0.5 text-xs font-medium text-success"
						>
							<span class="size-2 shrink-0 rounded-full bg-success" aria-hidden="true" />
							{{ m.common_now() }}
						</span>

						<span
							v-if="isSkipped"
							class="inline-flex items-center gap-1 rounded-full bg-destructive px-2 py-0.5 text-xs font-medium text-white"
						>
							<Ban class="size-3.5" aria-hidden="true" />
							{{ m.schedule_status_skipped() }}
						</span>
					</div>

					<div class="mt-1.5 flex flex-wrap items-center gap-x-2 gap-y-1">
						<span
							class="inline-flex items-start gap-1 text-sm leading-snug font-medium text-muted-foreground"
						>
							<Clock class="mt-px size-3.5 shrink-0" aria-hidden="true" />
							{{ formatDuration(event.durationSeconds) }}
						</span>

						<template v-if="event.user_subscription">
							<span
								class="inline-flex items-start gap-1 text-sm leading-snug font-medium text-muted-foreground"
							>
								<BellRing class="mt-px size-3.5 shrink-0" aria-hidden="true" />
								{{ m.subscribe_reminder({ count: event.user_subscription.leadMinutes }) }}
							</span>
							<span
								v-if="event.user_subscription.queued"
								class="inline-flex items-start gap-1 text-sm leading-snug font-medium text-muted-foreground"
							>
								<CloudOff class="mt-px size-3.5 shrink-0" aria-hidden="true" />
								{{ m.subscribe_queued_badge() }}
							</span>
						</template>
					</div>
				</div>

				<div class="ml-auto flex shrink-0 items-start">
					<button
						type="button"
						class="flex size-11 items-center justify-center rounded-lg transition-colors focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
						:class="
							event.user_subscription
								? 'text-primary hover:bg-primary/10'
								: 'text-muted-foreground hover:bg-accent hover:text-foreground'
						"
						:aria-label="event.user_subscription ? m.common_unsubscribe() : m.common_subscribe()"
						:aria-pressed="event.user_subscription !== null"
						@click="event.user_subscription ? handleUnsubscribe() : handleSubscribe()"
					>
						<BellRing v-if="event.user_subscription" class="size-5" aria-hidden="true" />
						<Bell v-else class="size-5" aria-hidden="true" />
					</button>

					<EventStaffActions
						v-if="canManageSchedule(user)"
						v-model:optimistic-skipped="optimisticSkipped"
						:event="event"
						:is-skipped="isSkipped"
					/>
				</div>
			</div>
		</div>
	</div>

	<SubscribeModal v-if="subscribeModal" v-model:open="subscribeModal" :event="event" />
	<UnsubscribeModal v-if="unsubscribeModal" v-model:open="unsubscribeModal" :event="event" />
</template>
