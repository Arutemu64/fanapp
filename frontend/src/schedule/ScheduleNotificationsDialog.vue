<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';
import { DialogRoot } from 'reka-ui';
import { shallowRef, watch } from 'vue';
import { RouterLink } from 'vue-router';
import { toast } from 'vue-sonner';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';

import { updateCurrentUserSettingsMutation } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

import RichMessage from '../components/RichMessage.vue';
import DialogContent from '../components/ui/DialogContent.vue';
import SwitchRow from '../components/ui/SwitchRow.vue';

const props = defineProps<{
	user: CurrentUserResponse;
}>();

const open = defineModel<boolean>('open', { default: false });

const { refresh } = useSessionStore();
const offlineGate = useOfflineWriteGate();

const settingsMutation = useMutation({
	...updateCurrentUserSettingsMutation(),
	onSuccess: () => refresh().catch(() => toast.error(m.error_connection_failed()))
});

const receiveAll = shallowRef(props.user.settings.receiveAllAnnouncements);
watch(
	() => props.user.settings.receiveAllAnnouncements,
	(next) => {
		if (!settingsMutation.isPending.value) receiveAll.value = next;
	}
);

const toggleReceiveAll = offlineGate.guard((checked: boolean) => {
	receiveAll.value = checked;
	settingsMutation.mutate(
		{ body: { receiveAllAnnouncements: checked } },
		{
			onError: () => {
				toast.error(m.push_settings_update_failed());
				receiveAll.value = props.user.settings.receiveAllAnnouncements;
			}
		}
	);
});
</script>

<template>
	<DialogRoot v-model:open="open">
		<DialogContent
			:title="m.schedule_notifications_title()"
			:description="m.push_all_announcements_description()"
		>
			<div class="flex flex-col gap-3">
				<div class="panel">
					<SwitchRow
						:title="m.push_all_announcements_title()"
						:description="m.push_all_announcements_description()"
						:checked="receiveAll"
						:disabled="settingsMutation.isPending.value"
						:blocked="offlineGate.blocked.value"
						@change="toggleReceiveAll"
					/>
				</div>

				<p class="text-sm leading-relaxed text-muted-foreground">
					<RichMessage :parts="m.schedule_notifications_channels.parts()">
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
			</div>
		</DialogContent>
	</DialogRoot>
</template>
