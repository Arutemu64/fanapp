<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { DialogRoot } from 'reka-ui';
import { computed, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	enableTelegramNotifications,
	enableVkNotifications,
	updateCurrentUserSettings
} from '#lib/api/generated/index.js';
import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { getSocialProviderLabel } from '#lib/utils/users.js';

import DialogContent from '../components/ui/DialogContent.vue';
import SwitchRow from '../components/ui/SwitchRow.vue';
const props = defineProps<{ provider: 'telegram' | 'vk'; chat?: string | null }>();
const session = useSessionStore();
const { user } = storeToRefs(session);
const { refresh } = session;
const { blocked, guard } = useOfflineWriteGate();
const open = shallowRef(false);
const vk = computed(() => props.provider === 'vk');
const connected = computed(() =>
	user.value?.socialIdentities.some((s) => s.provider === props.provider)
);
const key = computed(() => (vk.value ? 'receiveVkNotifications' : 'receiveTelegramNotifications'));
const enabled = computed(() => !!connected.value && !!user.value?.settings[key.value]);
const description = computed(() => {
	if (!connected.value) return m.vk_notifications_connect_first();
	return vk.value ? m.vk_notifications_on_description() : m.telegram_notifications_on_description();
});
const { mutate, isPending } = useMutation({
	async mutationFn(enable: boolean) {
		if (!enable)
			await updateCurrentUserSettings({ body: { [key.value]: false }, throwOnError: true });
		else if (vk.value) await enableVkNotifications({ throwOnError: true });
		else await enableTelegramNotifications({ throwOnError: true });
		await refresh();
	},
	onSuccess: (_, enable) => {
		open.value = false;
		if (enable) toast.success(vk.value ? m.vk_enabled() : m.telegram_enabled());
	},
	onError: (err) => toast.error(getApiErrorDetail(err) ?? m.push_settings_update_failed())
});
const toggle = guard((checked: boolean) => {
	if (checked) open.value = true;
	else mutate(false);
});
const check = guard(() => mutate(true));
const intro = computed(() => (vk.value ? m.vk_modal_intro() : m.telegram_modal_intro()));
</script>
<template>
	<div v-if="vk || connected">
		<SwitchRow
			:title="getSocialProviderLabel(provider)"
			:description="description"
			:checked="enabled"
			:blocked="blocked"
			:disabled="!connected || isPending"
			@change="toggle"
		/>
		<template v-if="vk">
			<RouterLink v-if="!connected" class="quiet" to="/profile/account">{{
				m.vk_connect()
			}}</RouterLink>
			<button type="button" class="quiet text-sm" @click="open = true">
				{{ m.vk_how_it_works() }}
			</button>
		</template>
		<DialogRoot v-model:open="open">
			<DialogContent
				:title="vk ? m.vk_modal_title() : m.telegram_modal_title()"
				:description="intro"
			>
				<div class="form-stack">
					<p>{{ intro }}</p>
					<RouterLink v-if="!connected" class="secondary" to="/profile/account">{{
						m.vk_connect()
					}}</RouterLink>
					<p>{{ vk ? m.vk_modal_step_allow() : m.telegram_modal_step_unblock() }}</p>
					<a v-if="chat" class="secondary" :href="chat" target="_blank" rel="noopener noreferrer">{{
						vk ? m.vk_modal_open_community() : m.telegram_modal_open_bot()
					}}</a>
					<template v-if="connected">
						<p>{{ vk ? m.vk_modal_step_check() : m.telegram_modal_step_check() }}</p>
						<button
							type="button"
							class="action"
							:aria-disabled="blocked"
							:disabled="isPending"
							@click="check"
						>
							{{ isPending ? m.common_checking() : m.messenger_check() }}
						</button>
					</template>
				</div>
			</DialogContent>
		</DialogRoot>
	</div>
</template>
