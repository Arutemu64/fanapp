<script setup lang="ts">
import { useMutation, useQuery } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { computed } from 'vue';
import { toast } from 'vue-sonner';

import { getDeployment } from '#lib/api/deployment.js';
import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getPublicConfigOptions,
	sendTestNotificationMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { m } from '#lib/paraglide/messages.js';

import DevicePushRow from '../notifications/DevicePushRow.vue';
import MessengerRow from '../notifications/MessengerRow.vue';
useTitle(m.document_title({ title: m.notifications_settings_title() }));
const { data: config } = useQuery(getPublicConfigOptions());
const channels = computed(() => getDeployment(config.value)?.notifications);
const { blocked, guard } = useOfflineWriteGate();
const { mutate, isPending } = useMutation(sendTestNotificationMutation());
const send = guard(() =>
	mutate(
		{},
		{
			onSuccess: () => toast.success(m.push_test_sent()),
			onError: (err) => toast.error(getApiErrorDetail(err) ?? m.push_test_failed())
		}
	)
);
</script>
<template>
	<div class="mx-auto max-w-lg space-y-4">
		<h1 class="text-headline">{{ m.notifications_settings_title() }}</h1>
		<p class="hint">{{ m.push_settings_intro() }}</p>
		<h2 class="text-section">{{ m.push_channels_title() }}</h2>
		<div class="panel divide-y">
			<DevicePushRow :vapid-key="channels?.vapidPublicKey" />
			<MessengerRow
				v-if="channels?.telegramEnabled"
				provider="telegram"
				:chat="channels.telegramBotUsername ? 'https://t.me/' + channels.telegramBotUsername : null"
			/>
			<MessengerRow
				v-if="channels?.vkEnabled"
				provider="vk"
				:chat="channels.vkGroupId ? 'https://vk.ru/write-' + channels.vkGroupId : null"
			/>
		</div>
		<p class="hint">{{ m.push_test_hint() }}</p>
		<button
			type="button"
			class="secondary w-full aria-disabled:opacity-55"
			:disabled="isPending"
			:aria-disabled="blocked"
			@click="send"
		>
			{{ isPending ? m.common_sending() : m.push_test_action() }}
		</button>
	</div>
</template>
