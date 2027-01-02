<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { v7 as uuidv7 } from 'uuid';
import { shallowRef, useId } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorCode, getApiErrorDetail, getApiFieldError } from '#lib/api/errors.js';
import { handOffWhenQueued } from '#lib/api/useQueuedWrite.js';
import { queuedFeedbackOptions } from '#lib/api/writeQueue.js';
import { m } from '#lib/paraglide/messages.js';

useTitle(m.document_title({ title: m.feedback_title() }));
const MAX_LENGTH = 2000;
const hintId = useId();
let feedbackId = uuidv7();
const text = shallowRef('');
const error = shallowRef('');
const mutation = useMutation(queuedFeedbackOptions());
const { isPending } = mutation;
function reset() {
	feedbackId = uuidv7();
	text.value = '';
	error.value = '';
}
handOffWhenQueued(mutation, () => {
	toast.info(m.feedback_queued());
	reset();
});
function submit() {
	if (!text.value.trim()) {
		error.value = m.feedback_validation_empty();
		return;
	}
	error.value = '';
	mutation.mutate(
		{ body: { feedbackId, text: text.value.trim() } },
		{
			onSuccess: () => {
				toast.success(m.feedback_sent());
				reset();
			},
			onError: (err) => {
				if (getApiErrorCode(err) === 'FEEDBACK_ALREADY_EXISTS') feedbackId = uuidv7();
				error.value =
					getApiFieldError(err, 'text') ?? getApiErrorDetail(err) ?? m.feedback_send_failed();
			}
		}
	);
}
</script>
<template>
	<form class="form-stack mx-auto max-w-lg" @submit.prevent="submit">
		<h1 class="text-headline">{{ m.feedback_title() }}</h1>
		<p>{{ m.feedback_description() }}</p>
		<label
			>{{ m.feedback_field_label() }}
			<textarea
				v-model="text"
				rows="6"
				class="field py-3 font-normal"
				:placeholder="m.feedback_placeholder()"
				:maxlength="MAX_LENGTH"
				:disabled="isPending"
				:aria-invalid="!!error"
				:aria-describedby="hintId"
				@input="error = ''"
			/>
		</label>
		<p v-if="error" :id="hintId" role="alert">{{ error }}</p>
		<p v-else :id="hintId" class="hint">
			{{ m.feedback_chars_left({ count: MAX_LENGTH - text.length }) }}
		</p>
		<button type="submit" class="action" :disabled="isPending">
			{{ isPending ? m.common_sending() : m.feedback_submit() }}
		</button>
	</form>
</template>
