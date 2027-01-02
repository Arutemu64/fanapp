<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';

import { getApiErrorDetail } from '#lib/api/errors.js';
import { drawVotingContestWinnerMutation } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
defineProps<{ size: number }>();
const { data, error, mutate, isPending } = useMutation(drawVotingContestWinnerMutation());
</script>

<template>
	<section class="panel form-stack p-4">
		<h2 class="text-section">{{ m.voting_draw_title() }}</h2>
		<p class="hint">{{ m.voting_draw_hint() }}</p>
		<p>{{ m.voting_draw_pool({ count: data?.poolSize ?? size }) }}</p>
		<div role="status">
			<p v-if="data?.winner">
				{{ m.voting_winner() }} <strong>{{ data.winner.username }}</strong>
			</p>
			<p v-else-if="data">{{ m.voting_draw_empty() }}</p>
			<p v-else-if="!size" class="hint">{{ m.voting_draw_disabled_hint() }}</p>
		</div>
		<p v-if="error" role="alert">{{ getApiErrorDetail(error) ?? m.voting_draw_failed() }}</p>
		<button
			type="button"
			class="secondary"
			:disabled="isPending || !(data?.poolSize ?? size)"
			@click="mutate({})"
		>
			{{ isPending ? m.voting_drawing() : data ? m.voting_draw_again() : m.voting_draw_action() }}
		</button>
	</section>
</template>
