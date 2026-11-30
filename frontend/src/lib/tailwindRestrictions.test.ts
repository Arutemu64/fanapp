import { ESLint } from 'eslint';
import { fileURLToPath } from 'node:url';
import { expect, it } from 'vitest';

const RESTRICTED_CLASSES = [
	'sm:text-lg',
	'sm:text-base/relaxed',
	'sm:hover:text-base',
	'dark:md:text-sm',
	'@md:text-lg',
	'min-[25rem]:text-xs',
	'text-xl',
	'text-xl/8',
	'text-2xl',
	'hover:text-lg',
	'text-[13px]',
	'text-[13px]/6',
	'text-red-500',
	'bg-gray-100/50',
	'dark:border-zinc-700',
	'text-[#fff]',
	'bg-[#fff]/50',
	'z-31',
	'z-39',
	'z-40',
	'z-50',
	'hover:z-100',
	'z-[60]'
];

const ALLOWED_CLASSES = [
	'text-sm',
	'text-sm/6',
	'text-base',
	'text-xs',
	'text-body',
	'text-section',
	'hover:text-foreground',
	'sm:text-primary',
	'sm:text-left',
	'text-muted-foreground',
	'text-primary',
	'bg-primary-600',
	'text-white',
	'bg-muted',
	'text-destructive',
	'z-0',
	'z-10',
	'z-30',
	'-z-10',
	'z-(--z-overlay)',
	'z-(--z-chrome)'
];

it(
	'enforces Tailwind class restrictions in the project ESLint config',
	{ timeout: 20_000 },
	async () => {
		const restrictionRule = 'better-tailwindcss/no-restricted-classes';
		const lint = new ESLint({
			cwd: fileURLToPath(new URL('../../', import.meta.url)),
			ruleFilter: (rule) => rule.ruleId === restrictionRule,
			// The rule reads Svelte markup and does not need a TypeScript project.
			overrideConfig: { languageOptions: { parserOptions: { projectService: false } } }
		});
		const classes = [...RESTRICTED_CLASSES, ...ALLOWED_CLASSES];
		const markup = classes.map((className) => `<p class="${className}">Проверка</p>`).join('\n');
		const [result] = await lint.lintText(markup, { filePath: 'src/lib/tailwind-probe.svelte' });

		const diagnostics = result?.messages.map(({ line, ruleId, severity }) => ({
			className: classes[line - 1],
			ruleId,
			severity
		}));
		expect(diagnostics).toEqual(
			RESTRICTED_CLASSES.map((className) => ({ className, ruleId: restrictionRule, severity: 2 }))
		);
	}
);
