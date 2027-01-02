<script setup lang="ts">
import { useQueryClient } from '@tanstack/vue-query';
import { useClipboard, useTimeoutFn } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { DialogRoot } from 'reka-ui';
import { computed, shallowRef, watch } from 'vue';
import { toast } from 'vue-sonner';

import { resetOffline } from '#lib/api/offline.js';
import { m } from '#lib/paraglide/messages.js';
import { useInstall } from '#lib/services/install.js';
import { useSessionStore } from '#lib/stores/session.js';

import DialogContent from '../components/ui/DialogContent.vue';
import { collectDiagnostics } from './collectDiagnostics';
import { buildSections, type DiagnosticsSnapshot, formatReport } from './diagnostics';
const version = __APP_VERSION__;
const build = __APP_BUILD__;
const { installed } = useInstall();
const { user, reachable } = storeToRefs(useSessionStore());
const queryClient = useQueryClient();
const { copy } = useClipboard({ legacy: true });
const open = shallowRef(false);
const confirming = shallowRef(false);
const snapshot = shallowRef<DiagnosticsSnapshot>();
const captured = shallowRef(0);
const sections = computed(() =>
	snapshot.value ? buildSections(snapshot.value, captured.value) : []
);
let taps = 0;
const timer = useTimeoutFn(
	() => {
		taps = 0;
	},
	2000,
	{ immediate: false }
);
function tap() {
	if (!taps) timer.start();
	if (++taps === 5) {
		open.value = true;
		taps = 0;
	}
}
watch(open, async (shown, _, cleanup) => {
	confirming.value = false;
	snapshot.value = undefined;
	if (!shown) return;
	const controller = new AbortController();
	cleanup(() => controller.abort());
	const data = await collectDiagnostics({
		user: user.value ?? null,
		version,
		build,
		installed: installed.value,
		queryClient,
		signal: controller.signal,
		reachable: reachable.value
	});
	if (controller.signal.aborted) return;
	captured.value = Date.now();
	snapshot.value = data;
});
async function copyReport() {
	if (!snapshot.value) return;
	try {
		await copy(formatReport(snapshot.value, captured.value));
		toast.success(m.diagnostics_report_copied());
	} catch {
		toast.error(m.diagnostics_copy_failed());
	}
}
async function reset() {
	if (!reachable.value) return toast.error(m.diagnostics_reset_offline());
	await resetOffline(queryClient);
}
</script>
<template>
	<footer class="pt-4 text-center text-xs text-muted-foreground">
		<p>
			{{ m.footer_with_love() }}
			<a
				class="inline-flex min-h-6 items-center underline"
				href="https://arutemu64.com/"
				target="_blank"
				rel="noopener noreferrer"
				>Arutemu64</a
			>
		</p>
		<button type="button" class="min-h-11 select-none" @click="tap">
			{{ version ? m.footer_version({ version }) : m.diag_no_version() }} {{ build.slice(0, 7) }}
		</button>
	</footer>
	<DialogRoot v-model:open="open">
		<DialogContent :title="m.diagnostics_title()" :description="m.diagnostics_description()">
			<div class="form-stack">
				<p class="hint">{{ m.diagnostics_description() }}</p>
				<section v-for="section in sections" :key="section.title">
					<h3 class="font-semibold">{{ section.title }}</h3>
					<dl class="text-sm">
						<div
							v-for="row in section.rows"
							:key="row.label"
							class="flex justify-between gap-3 py-1"
						>
							<dt class="text-muted-foreground">{{ row.label }}</dt>
							<dd class="text-right wrap-anywhere">{{ row.value }}</dd>
						</div>
					</dl>
				</section>
				<button type="button" class="secondary" :disabled="!snapshot" @click="copyReport">
					{{ m.diagnostics_copy_report() }}
				</button>
				<template v-if="confirming">
					<h3 class="font-semibold">{{ m.diagnostics_reset_confirm_title() }}</h3>
					<p>{{ m.diagnostics_reset_confirm_description() }}</p>
					<button type="button" class="secondary text-destructive" @click="reset">
						{{ m.common_reset() }}
					</button>
					<button type="button" class="quiet" @click="confirming = false">
						{{ m.common_cancel() }}
					</button>
				</template>
				<button v-else type="button" class="quiet" @click="confirming = true">
					{{ m.diagnostics_reset_action() }}
				</button>
			</div>
		</DialogContent>
	</DialogRoot>
</template>
