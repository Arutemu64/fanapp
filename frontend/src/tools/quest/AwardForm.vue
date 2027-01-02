<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { useFocus } from '@vueuse/core';
import { v7 as uuidv7 } from 'uuid';
import { computed, shallowRef, useId, useTemplateRef } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorCode, getApiErrorDetail, getApiFieldError } from '#lib/api/errors.js';
import { listQuestAwardsQueryKey } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { handOffWhenQueued } from '#lib/api/useQueuedWrite.js';
import { queuedAwardOptions } from '#lib/api/writeQueue.js';
import { m } from '#lib/paraglide/messages.js';

import { type AwardTarget, isUnverified } from './awardTarget.js';
const amount = defineModel<string>('amount', { required: true });
const message = defineModel<string>('message', { required: true });
const { player, max } = defineProps<{ player: AwardTarget; max: number }>();
const emit = defineEmits<{ done: [] }>();
const rangeId = useId();
const hintId = useId();
useFocus(useTemplateRef('title'), { initialValue: true });
const points = useTemplateRef<HTMLInputElement>('points');
const reason = useTemplateRef<HTMLInputElement>('reason');
const presets = computed(() => [5, 10, 20, 50].filter((n) => n <= max));
const error = shallowRef('');
const client = useQueryClient();
const mutation = useMutation(queuedAwardOptions());
const { isPending } = mutation;
let awardId = uuidv7();
handOffWhenQueued(mutation, () => {
	toast.info(m.quest_tool_award_queued());
	emit('done');
});
function submit() {
	const count = Number(amount.value);
	if (!/^\d+$/.test(amount.value.trim()) || count < 1 || count > max) {
		error.value = m.quest_tool_validation_amount({ max });
		points.value?.focus();
		return;
	}
	if (!message.value.trim()) {
		error.value = m.quest_tool_validation_message();
		reason.value?.focus();
		return;
	}
	error.value = '';
	mutation.mutate(
		{ body: { awardId, userNumber: player.number, amount: count, message: message.value.trim() } },
		{
			onSuccess: () => {
				toast.success(
					isUnverified(player)
						? m.quest_tool_award_sent()
						: m.quest_tool_awarded({ username: player.username, points: m.quest_points({ count }) })
				);
				emit('done');
			},
			onError: (err) => {
				if (getApiErrorCode(err) === 'QUEST_AWARD_ALREADY_EXISTS') {
					awardId = uuidv7();
					void client.invalidateQueries({ queryKey: listQuestAwardsQueryKey() });
				}
				error.value =
					getApiFieldError(err, 'amount') ??
					getApiFieldError(err, 'message') ??
					getApiErrorDetail(err) ??
					m.quest_tool_award_failed();
			}
		}
	);
}
</script>

<template>
	<form class="form-stack panel p-4" @submit.prevent="submit" @input="error = ''">
		<div class="flex flex-wrap items-center justify-between gap-2">
			<h2 ref="title" tabindex="-1" class="text-section">
				{{
					isUnverified(player)
						? m.quest_tool_unverified_player({ number: player.number })
						: '@' + player.username
				}}
			</h2>
			<button type="button" class="secondary" :disabled="isPending" @click="emit('done')">
				{{ m.quest_tool_change_player() }}
			</button>
		</div>
		<p class="hint">
			{{
				isUnverified(player)
					? m.quest_tool_unverified_hint()
					: m.quest_points({ count: player.points })
			}}
		</p>
		<label
			>{{ m.quest_tool_amount_label()
			}}<input
				ref="points"
				v-model="amount"
				class="field"
				inputmode="numeric"
				autocomplete="off"
				:readonly="isPending"
				:aria-describedby="rangeId"
		/></label>
		<div class="flex flex-wrap gap-2" role="group" :aria-label="m.quest_tool_amount_presets()">
			<button
				v-for="n in presets"
				:key="n"
				type="button"
				:class="amount === String(n) ? 'action' : 'secondary'"
				:aria-pressed="amount === String(n)"
				:disabled="isPending"
				@click="
					amount = String(n);
					error = '';
				"
			>
				{{ n }}
			</button>
		</div>
		<p :id="rangeId" class="hint">{{ m.quest_tool_amount_hint({ max }) }}</p>
		<label
			>{{ m.quest_tool_message_label()
			}}<input
				ref="reason"
				v-model="message"
				class="field"
				:placeholder="m.quest_tool_message_placeholder()"
				maxlength="200"
				autocomplete="off"
				:aria-describedby="hintId"
				:readonly="isPending"
		/></label>
		<p :id="hintId" class="hint">{{ m.quest_tool_message_hint() }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="isPending">{{ m.quest_tool_submit() }}</button>
	</form>
</template>
