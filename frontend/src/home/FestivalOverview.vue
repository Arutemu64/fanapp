<script setup lang="ts">
import { useAsyncState } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed } from 'vue';

import type { PublicConfigResponse } from '#lib/api/generated/index.js';

import { getDeployment } from '#lib/api/deployment.js';
import { m } from '#lib/paraglide/messages.js';
import { useInstall } from '#lib/services/install.js';
import { getDevicePushState } from '#lib/services/pushDevice.js';
import { useSessionStore } from '#lib/stores/session.js';
import { hasVotingEnded, isVotingOpenNow } from '#lib/utils/votingStatus.js';

import type { FestivalPhase } from './festivalPhase';

import StaleDataNotice from '../components/StaleDataNotice.vue';
import { useProgramme } from '../schedule/useProgramme';
import { useVotingStatus } from '../voting/useVotingStatus';
import FestivalHero from './FestivalHero.vue';
import { getNotificationsOn, getReadySteps } from './readySteps';
import ReadySteps from './ReadySteps.vue';
import { getStageSnapshot } from './stage';
import UpNext from './UpNext.vue';
import VotingCard from './VotingCard.vue';

const { config, phase, now } = defineProps<{
	config: PublicConfigResponse;
	phase: FestivalPhase;
	now: number;
}>();
const { user, reachable } = storeToRefs(useSessionStore());
const { available, installed, pushRequiresInstall } = useInstall();
const { state: device } = useAsyncState(() => getDevicePushState(), 'unknown' as const);
const { schedule, scheduleQuery } = useProgramme();
const { isRefetchError: scheduleRefetchError, dataUpdatedAt: scheduleCachedAt } = scheduleQuery;
const { status } = useVotingStatus();
const stage = computed(() =>
	phase === 'during' ? getStageSnapshot(schedule.value, config.scheduleChangeoverSeconds) : null
);
const votingOpen = computed(() => isVotingOpenNow(status.value, now));
const subscribed = computed(() => schedule.value.some((event) => event.user_subscription !== null));
const steps = computed(() =>
	phase === 'after'
		? []
		: getReadySteps({
				signedIn: !!user.value,
				hasTicket: !!user.value?.ticket,
				votingEnded: hasVotingEnded(status.value?.votingEndsAt, now),
				ticketAskedElsewhere: votingOpen.value && status.value?.status === 'no_ticket',
				hasProgramme: schedule.value.length > 0,
				hasSubscriptions: subscribed.value,
				notificationsOn: getNotificationsOn(
					user.value ?? null,
					device.value,
					getDeployment(config)?.notifications
				),
				install: installed.value ? 'installed' : available.value ? 'available' : 'unavailable',
				installBeforeNotifications: pushRequiresInstall.value
			})
);
</script>

<template>
	<div
		class="grid min-w-0 gap-5"
		:class="{ 'xl:grid-cols-[2fr_1fr]': stage?.featured && (steps.length || votingOpen) }"
	>
		<div class="min-w-0 space-y-4">
			<FestivalHero :config :phase :now :featured="stage?.featured ?? null" />
			<StaleDataNotice
				v-if="stage?.featured && (scheduleRefetchError || !reachable)"
				:message="m.schedule_cached_notice()"
				:cached-at="scheduleCachedAt"
			/>
			<UpNext v-if="stage && (stage.featured?.live || stage.upNext.length)" :stage />
		</div>
		<div v-if="steps.length || votingOpen" class="min-w-0 space-y-5">
			<VotingCard v-if="votingOpen" :status :now />
			<ReadySteps
				v-if="steps.length"
				:steps
				:heading="phase === 'before' ? m.home_ready_heading_before() : m.home_ready_heading_setup()"
			/>
		</div>
	</div>
</template>
