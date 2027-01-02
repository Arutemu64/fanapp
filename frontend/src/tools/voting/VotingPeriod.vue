<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getVotingDashboardQueryKey,
	getVotingStatusQueryKey,
	setVotingTimeRangeMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import {
	fromEventDateTimeLocal,
	isEventLocalTime,
	toEventDateTimeLocal
} from '#lib/utils/formatters.js';
const {
	zone,
	start: initialStart,
	end: initialEnd
} = defineProps<{ zone: string; start: string | null; end: string | null }>();
const start = shallowRef(initialStart ? toEventDateTimeLocal(initialStart) : '');
const end = shallowRef(initialEnd ? toEventDateTimeLocal(initialEnd) : '');
const error = shallowRef('');
const client = useQueryClient();
const { mutate, isPending } = useMutation({
	...setVotingTimeRangeMutation(),
	onSuccess: (_, vars) => {
		if (!vars.body.votingStartsAt) start.value = '';
		if (!vars.body.votingEndsAt) end.value = '';
		toast.success(m.voting_period_saved());
		void client.invalidateQueries({ queryKey: getVotingDashboardQueryKey() });
		void client.invalidateQueries({ queryKey: getVotingStatusQueryKey() });
	},
	onError: (err) => (error.value = getApiErrorDetail(err) ?? m.voting_period_save_failed())
});
function save(reset = false) {
	error.value = '';
	if (!reset && [start.value, end.value].some((time) => time !== '' && !isEventLocalTime(time))) {
		error.value = m.event_time_invalid();
		return;
	}
	mutate({
		body: {
			votingStartsAt: !reset && start.value ? fromEventDateTimeLocal(start.value) : null,
			votingEndsAt: !reset && end.value ? fromEventDateTimeLocal(end.value) : null
		}
	});
}
</script>

<template>
	<form class="form-stack panel p-4" @submit.prevent="save()">
		<h2 class="text-section">{{ m.voting_period_title() }}</h2>
		<p class="hint">{{ m.voting_period_hint({ zone }) }}</p>
		<div class="grid gap-3 sm:grid-cols-2">
			<label class="min-w-0"
				>{{ m.common_start()
				}}<input v-model="start" type="datetime-local" class="field min-w-0" :disabled="isPending"
			/></label>
			<label class="min-w-0"
				>{{ m.common_end()
				}}<input v-model="end" type="datetime-local" class="field min-w-0" :disabled="isPending"
			/></label>
		</div>
		<p v-if="error" role="alert">{{ error }}</p>
		<div class="flex flex-wrap gap-2">
			<button type="submit" class="action flex-1" :disabled="isPending">
				{{ m.common_save() }}
			</button>
			<button
				type="button"
				class="secondary"
				:disabled="isPending || (!start && !end)"
				@click="save(true)"
			>
				{{ m.common_reset() }}
			</button>
		</div>
	</form>
</template>
