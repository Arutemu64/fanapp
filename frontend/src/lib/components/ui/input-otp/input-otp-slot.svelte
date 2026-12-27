<script lang="ts">
	// Deviates from upstream: ring-ring/50 falls short of WCAG 1.4.11 (about 2.4:1 vs 3:1).
	import { PinInput as InputOTPPrimitive } from 'bits-ui';

	import { cn } from '#lib/utils.js';

	let {
		ref = $bindable(null),
		cell,
		// Deviates from upstream: keep forwarding a caller's custom cell snippet.
		child: customChild,
		class: className,
		...restProps
	}: InputOTPPrimitive.CellProps = $props();
</script>

<InputOTPPrimitive.Cell
	{cell}
	bind:ref
	data-slot="input-otp-slot"
	class={cn(
		// Deviates from upstream: OTP cells need a 44px tap target and large, bold digits.
		'relative flex h-11 w-11 items-center justify-center border-y border-e border-input text-lg font-bold transition-all outline-none first:rounded-s-md first:border-s last:rounded-e-md aria-invalid:border-destructive sm:h-12 dark:bg-input/30',
		cell.isActive &&
			'z-10 border-ring ring-[3px] ring-ring ring-offset-background aria-invalid:border-destructive aria-invalid:ring-destructive/20 dark:aria-invalid:ring-destructive/40',
		className
	)}
	{...restProps}
>
	{#snippet child({ props })}
		{#if customChild}
			{@render customChild({ props })}
		{:else}
			<div {...props} data-active={cell.isActive}>
				{cell.char}
				{#if cell.hasFakeCaret}
					<div class="pointer-events-none absolute inset-0 flex items-center justify-center">
						<div class="h-4 w-px animate-caret-blink bg-foreground duration-1000"></div>
					</div>
				{/if}
			</div>
		{/if}
	{/snippet}
</InputOTPPrimitive.Cell>
