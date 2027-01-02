<script setup lang="ts">
import { CircleCheck, ScanLine } from '@lucide/vue';
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { DialogRoot } from 'reka-ui';
import { defineAsyncComponent, shallowRef, useId } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getVotingStatusQueryKey,
	linkTicketMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { useSessionStore } from '#lib/stores/session.js';

import DialogContent from '../components/ui/DialogContent.vue';
import TicketNumberIllustration from '../profile/TicketNumberIllustration.vue';
const BarcodeScanner = defineAsyncComponent(() => import('../components/BarcodeScanner.vue'));
useTitle(m.document_title({ title: m.ticket_title() }));
const session = useSessionStore();
const { user } = storeToRefs(session);
const { refresh } = session;
const { blocked, guard } = useOfflineWriteGate();
const queries = useQueryClient();
const ticketId = useId();
const hintId = useId();
const errorId = useId();
const barcode = shallowRef('');
const error = shallowRef('');
const scanner = shallowRef(false);
const open = guard(() => {
	scanner.value = true;
});
const { mutate, isPending } = useMutation(linkTicketMutation());
const link = guard(() => {
	const value = barcode.value.trim();
	if (!value) {
		error.value = m.ticket_validation_required();
		return;
	}
	error.value = '';
	mutate(
		{ body: { barcode: value } },
		{
			onSuccess: () => {
				trackEvent('ticket-link');
				toast.success(m.ticket_linked());
				void queries.invalidateQueries({ queryKey: getVotingStatusQueryKey() });
				void refresh().catch(() => {
					error.value = m.error_connection_failed();
				});
			},
			onError: (err) => {
				error.value = getApiErrorDetail(err) ?? m.ticket_link_failed();
			}
		}
	);
});
function scanned(text: string) {
	if (!scanner.value) return;
	scanner.value = false;
	barcode.value = text;
	link();
}
</script>
<template>
	<div class="mx-auto max-w-md space-y-4">
		<h1 class="text-headline">{{ m.ticket_title() }}</h1>
		<p>{{ m.ticket_link_description() }}</p>
		<div v-if="user?.ticket" class="panel space-y-2 p-4">
			<strong class="flex items-center gap-2 text-success"
				><CircleCheck aria-hidden="true" />{{ m.ticket_linked() }}</strong
			>
			<p>
				{{ m.ticket_number_prefix() }}
				<span class="font-mono wrap-anywhere">{{ user.ticket.barcode }}</span>
			</p>
		</div>
		<form v-else class="form-stack" @submit.prevent="link">
			<label :for="ticketId">{{ m.ticket_number_label() }}</label>
			<p :id="hintId" class="hint">{{ m.ticket_number_hint() }}</p>
			<TicketNumberIllustration />
			<input
				:id="ticketId"
				v-model="barcode"
				class="field"
				autocomplete="off"
				autocapitalize="off"
				enterkeyhint="go"
				:spellcheck="false"
				:aria-invalid="!!error"
				:aria-describedby="error ? `${hintId} ${errorId}` : hintId"
				:disabled="isPending"
				@input="error = ''"
			/>
			<p v-if="error" :id="errorId" role="alert">{{ error }}</p>
			<button
				type="submit"
				class="action aria-disabled:opacity-55"
				:disabled="isPending"
				:aria-disabled="blocked"
			>
				{{ isPending ? m.ticket_linking() : m.ticket_link_action() }}
			</button>
			<button
				type="button"
				class="secondary aria-disabled:opacity-55"
				:disabled="isPending"
				:aria-disabled="blocked"
				@click="open"
			>
				<ScanLine aria-hidden="true" />{{ m.ticket_scan_action() }}
			</button>
		</form>
		<DialogRoot v-model:open="scanner">
			<DialogContent :title="m.ticket_scan_title()" :description="m.ticket_scan_description()">
				<p class="hint mb-3">{{ m.ticket_scan_description() }}</p>
				<BarcodeScanner :formats="['QRCode', 'Code128']" @detect="scanned" />
			</DialogContent>
		</DialogRoot>
	</div>
</template>
