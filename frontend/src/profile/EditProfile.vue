<script setup lang="ts">
import { Dices, RefreshCw } from '@lucide/vue';
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { DialogClose } from 'reka-ui';
import { computed, shallowRef, useId } from 'vue';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	suggestUsernameOptions,
	updateCurrentUserMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { createAvatarSeed, getAvatarDataUri } from '#lib/utils/avatar.js';

const { user } = defineProps<{ user: CurrentUserResponse }>();
const emit = defineEmits<{ saved: [message: string] }>();
const client = useQueryClient();
const usernameId = useId();
const username = shallowRef(user.username);
const seed = shallowRef(user.avatarSeed);
const error = shallowRef('');
const avatar = computed(() => getAvatarDataUri(seed.value));
const suggestMutation = useMutation({
	mutationFn: () =>
		client.query({ ...suggestUsernameOptions(), staleTime: 0, gcTime: 0, retry: false })
});
const saveMutation = useMutation(updateCurrentUserMutation());
const busy = computed(() => suggestMutation.isPending.value || saveMutation.isPending.value);
function suggest() {
	if (busy.value) return;
	const before = username.value;
	error.value = '';
	suggestMutation.mutate(undefined, {
		onSuccess: (data) => {
			if (username.value === before) username.value = data.username;
		},
		onError: (err) => {
			error.value = getApiErrorDetail(err) ?? m.username_suggestion_failed();
		}
	});
}
function save() {
	if (busy.value) return;
	const name = username.value.trim();
	if (!/^[A-Za-zА-Яа-яЁё][A-Za-zА-Яа-яЁё0-9_]{2,24}$/.test(name)) {
		error.value = name ? m.username_pattern() : m.username_required();
		return;
	}
	error.value = '';
	const body = {
		username: name !== user.username ? name : undefined,
		avatarSeed: seed.value !== user.avatarSeed ? seed.value : undefined
	};
	saveMutation.mutate(
		{ body },
		{
			onSuccess: () => emit('saved', m.profile_updated()),
			onError: (err) => {
				error.value = getApiErrorDetail(err) ?? m.profile_update_failed();
			}
		}
	);
}
</script>

<template>
	<form class="form-stack" novalidate @submit.prevent="save">
		<div class="flex items-center justify-center gap-3">
			<img :src="avatar" alt="" class="size-20 rounded-full bg-muted" />
			<button
				class="secondary"
				type="button"
				:aria-label="m.avatar_another()"
				@click="seed = createAvatarSeed()"
			>
				<RefreshCw aria-hidden="true" />
			</button>
		</div>
		<label :for="usernameId">{{ m.username_label() }}</label>
		<div class="flex gap-2">
			<input
				:id="usernameId"
				v-model="username"
				class="field min-w-0"
				autocapitalize="off"
				@input="error = ''"
			/>
			<button
				type="button"
				class="secondary"
				:aria-label="m.username_another()"
				:disabled="busy"
				@click="suggest"
			>
				<Dices aria-hidden="true" />
			</button>
		</div>
		<p class="hint">
			{{ m.username_rule_length({ min: 3, max: 25 }) }} · {{ m.username_rule_start() }} ·
			{{ m.username_rule_rest() }}
		</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button
			type="submit"
			class="action"
			:disabled="busy || (seed === user.avatarSeed && username.trim() === user.username)"
		>
			{{ m.common_save() }}
		</button>
		<DialogClose class="secondary">{{ m.common_cancel() }}</DialogClose>
	</form>
</template>
