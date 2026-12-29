<script lang="ts">
	import Copy from '@lucide/svelte/icons/copy';
	import RotateCcw from '@lucide/svelte/icons/rotate-ccw';
	import Stethoscope from '@lucide/svelte/icons/stethoscope';
	import { useQueryClient } from '@tanstack/svelte-query';
	import { del } from 'idb-keyval';
	import { getAbortSignal, untrack } from 'svelte';

	import type { CurrentUserResponse } from '#lib/api/generated/index.js';

	import { QUERY_CACHE_KEY } from '#lib/api/queryPersister.js';
	import * as AlertDialog from '#lib/components/ui/alert-dialog/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getPwaService } from '#lib/services/pwa.svelte.js';
	import { reachability } from '#lib/services/reachability.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';

	import { collectDiagnostics } from '../collectDiagnostics.js';
	import { buildSections, type DiagnosticsSnapshot, formatReport } from '../diagnostics.js';

	interface Props {
		open: boolean;
		user: CurrentUserResponse | null;
		version: string;
		build: string;
	}

	let { open = $bindable(false), user, version, build }: Props = $props();

	const queryClient = useQueryClient();
	const pwa = getPwaService();
	const toastService = getToastService();

	let snapshot = $state.raw<DiagnosticsSnapshot | null>(null);
	let capturedAt = $state(0);
	let sections = $derived(snapshot ? buildSections(snapshot, capturedAt) : []);
	let confirmResetOpen = $state(false);
	let isResetting = $state(false);

	$effect(() => {
		if (!open) return;
		const account = user;
		const signal = getAbortSignal();
		const result = untrack(() =>
			collectDiagnostics({
				user: account,
				version,
				build,
				installed: pwa.isInstalled,
				queryClient,
				signal
			})
		);
		void result.then((report) => {
			if (signal.aborted) return;
			capturedAt = Date.now();
			snapshot = report;
		});
		return () => {
			snapshot = null;
		};
	});

	async function copyReport() {
		if (!snapshot) return;
		try {
			await navigator.clipboard.writeText(formatReport(snapshot, capturedAt));
			toastService.add(m.diagnostics_report_copied(), 'success');
		} catch (error) {
			console.error('Failed to copy diagnostics report:', error);
			toastService.add(m.diagnostics_copy_failed(), 'error');
		}
	}

	async function resetAndReload() {
		if (!reachability.current) {
			toastService.add(m.diagnostics_reset_offline(), 'error');
			return;
		}
		// bits-ui AlertDialog.Action does not auto-close on click.
		confirmResetOpen = false;
		isResetting = true;
		try {
			queryClient.clear();
			await del(QUERY_CACHE_KEY);
			if ('caches' in window) {
				const keys = await caches.keys();
				await Promise.all(keys.map((key) => caches.delete(key)));
			}
			if ('serviceWorker' in navigator) {
				const registrations = await navigator.serviceWorker.getRegistrations();
				await Promise.all(registrations.map((registration) => registration.unregister()));
			}
		} catch (error) {
			console.error('Diagnostics reset failed part-way:', error);
		}
		location.reload();
	}
</script>

<Dialog.Root bind:open>
	<Dialog.Content>
		<Dialog.Header>
			<Dialog.Title class="flex items-center gap-2">
				<Stethoscope class="size-5 text-muted-foreground" />
				{m.diagnostics_title()}
			</Dialog.Title>
			<Dialog.Description>
				{m.diagnostics_description()}
			</Dialog.Description>
		</Dialog.Header>

		<div class="flex flex-col gap-4">
			{#each sections as section (section.title)}
				<section>
					<h3 class="mb-1 text-sm font-semibold text-foreground">
						{section.title}
					</h3>
					<dl class="divide-y divide-border rounded-xl border border-border text-sm">
						{#each section.rows as row (row.label)}
							<div class="flex items-baseline justify-between gap-3 px-3 py-2">
								<dt class="text-muted-foreground">{row.label}</dt>
								<dd class="min-w-0 text-right font-medium wrap-break-word">{row.value}</dd>
							</div>
						{/each}
					</dl>
				</section>
			{/each}
		</div>

		<Dialog.Footer class="flex flex-col gap-2 sm:flex-col">
			<Button class="w-full" disabled={!snapshot} onclick={copyReport}>
				<Copy data-icon="inline-start" />
				{m.diagnostics_copy_report()}
			</Button>
			<Button
				variant="outline"
				class="w-full"
				disabled={!reachability.current || isResetting}
				onclick={() => (confirmResetOpen = true)}
			>
				<RotateCcw data-icon="inline-start" />
				{m.diagnostics_reset_action()}
			</Button>
			{#if !reachability.current}
				<p class="text-center text-sm leading-relaxed text-muted-foreground">
					{m.diagnostics_reset_hint()}
				</p>
			{/if}
		</Dialog.Footer>
	</Dialog.Content>
</Dialog.Root>

<AlertDialog.Root bind:open={confirmResetOpen}>
	<AlertDialog.Content>
		<AlertDialog.Header>
			<AlertDialog.Title>{m.diagnostics_reset_confirm_title()}</AlertDialog.Title>
			<AlertDialog.Description>
				{m.diagnostics_reset_confirm_description()}
			</AlertDialog.Description>
		</AlertDialog.Header>
		<AlertDialog.Footer>
			<AlertDialog.Cancel>{m.common_cancel()}</AlertDialog.Cancel>
			<AlertDialog.Action disabled={!reachability.current} onclick={resetAndReload}>
				{m.common_reset()}
			</AlertDialog.Action>
		</AlertDialog.Footer>
	</AlertDialog.Content>
</AlertDialog.Root>
