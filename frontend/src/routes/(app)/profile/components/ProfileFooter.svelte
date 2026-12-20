<script lang="ts">
	import Heart from '@lucide/svelte/icons/heart';
	import IconDotnet from '~icons/simple-icons/dotnet';
	import IconSvelte from '~icons/simple-icons/svelte';

	import type { CurrentUserResponse } from '#lib/api/generated/index.js';

	import { m } from '#lib/paraglide/messages.js';

	import DiagnosticsDialog from './DiagnosticsDialog.svelte';

	let { user }: { user: CurrentUserResponse | null } = $props();
	const appVersion = __APP_VERSION__;
	const buildId = __APP_BUILD__.slice(0, 7);

	const DIAGNOSTICS_TAPS = 5;
	const DIAGNOSTICS_TAP_WINDOW_MS = 2000;
	let versionTaps: number[] = [];
	let diagnosticsOpen = $state(false);

	function handleVersionTap() {
		const now = Date.now();
		versionTaps = [...versionTaps, now].filter((at) => now - at < DIAGNOSTICS_TAP_WINDOW_MS);
		if (versionTaps.length >= DIAGNOSTICS_TAPS) {
			versionTaps = [];
			diagnosticsOpen = true;
		}
	}
</script>

<footer class="mx-auto mt-auto max-w-2xl pt-6 text-center text-xs text-muted-foreground">
	<p class="flex items-center justify-center gap-1">
		{m.footer_powered_by()}
		<IconSvelte class="inline size-3.5 text-[#FF3E00]" />
		{m.footer_svelte_and()}
		<IconDotnet class="inline size-3.5 text-[#512BD4]" />
		{m.footer_backend()}
	</p>
	<p class="flex items-center justify-center gap-1">
		{m.footer_with_love()}
		<a
			href="https://arutemu64.com/"
			target="_blank"
			rel="noopener noreferrer"
			class="inline-flex min-h-6 items-center underline hover:text-foreground"
		>
			Arutemu64
		</a>
		<Heart class="inline size-3.5 text-red-400" />
	</p>
	{#if appVersion}
		<button
			type="button"
			class="inline-flex min-h-6 cursor-default items-center select-none"
			onclick={handleVersionTap}
		>
			{m.footer_version({ version: appVersion })}
			{#if buildId}· {buildId}{/if}
		</button>
	{/if}
</footer>
<DiagnosticsDialog bind:open={diagnosticsOpen} {user} version={appVersion} build={__APP_BUILD__} />
