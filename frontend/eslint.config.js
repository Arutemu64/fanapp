import comments from '@eslint-community/eslint-plugin-eslint-comments/configs';
import js from '@eslint/js';
import query from '@tanstack/eslint-plugin-query';
import vitest from '@vitest/eslint-plugin';
import prettier from 'eslint-config-prettier';
import oxlint from 'eslint-plugin-oxlint';
import perfectionist from 'eslint-plugin-perfectionist';
import playwright from 'eslint-plugin-playwright';
import vue from 'eslint-plugin-vue';
import accessibility from 'eslint-plugin-vuejs-accessibility';
import { defineConfig, includeIgnoreFile } from 'eslint/config';
import globals from 'globals';
import path from 'node:path';
import ts from 'typescript-eslint';

const gitignorePath = path.resolve(import.meta.dirname, '.gitignore');

export default defineConfig(
	includeIgnoreFile(gitignorePath),
	{ ignores: ['src/lib/api/generated/', 'src/lib/paraglide/'] },
	js.configs.recommended,
	ts.configs.strictTypeChecked,
	vue.configs['flat/recommended-error'],
	accessibility.configs['flat/recommended'],
	query.configs['flat/recommended'],
	comments.recommended,
	{
		linterOptions: {
			reportUnusedDisableDirectives: 'error',
			reportUnusedInlineConfigs: 'error'
		},
		plugins: { perfectionist },
		rules: {
			'@eslint-community/eslint-comments/require-description': [
				'error',
				{ ignore: ['eslint-enable'] }
			],
			'perfectionist/sort-imports': ['error', { type: 'natural' }],
			'perfectionist/sort-named-imports': ['error', { type: 'natural' }],
			'perfectionist/sort-exports': ['error', { type: 'natural' }],
			'perfectionist/sort-named-exports': ['error', { type: 'natural' }]
		}
	},
	{
		files: ['**/*.{ts,mts,cts,vue}'],
		languageOptions: {
			parserOptions: {
				projectService: true,
				tsconfigRootDir: import.meta.dirname,
				extraFileExtensions: ['.vue']
			}
		},
		rules: {
			'no-undef': 'off',
			'@typescript-eslint/consistent-type-imports': [
				'error',
				{ prefer: 'type-imports', fixStyle: 'separate-type-imports' }
			],
			'@typescript-eslint/consistent-type-exports': 'error',
			'@typescript-eslint/no-import-type-side-effects': 'error',
			'@typescript-eslint/no-unused-vars': [
				'error',
				{
					argsIgnorePattern: '^_',
					varsIgnorePattern: '^_',
					caughtErrorsIgnorePattern: '^_',
					ignoreRestSiblings: true
				}
			],
			'@typescript-eslint/strict-boolean-expressions': [
				'error',
				{ allowNullableString: true, allowNullableBoolean: true }
			],
			'@typescript-eslint/no-confusing-void-expression': ['error', { ignoreArrowShorthand: true }],
			'@typescript-eslint/switch-exhaustiveness-check': [
				'error',
				{ considerDefaultExhaustiveForUnions: true, requireDefaultForNonUnion: true }
			],
			'@typescript-eslint/require-array-sort-compare': ['error', { ignoreStringArrays: true }],
			'@typescript-eslint/prefer-readonly': 'error',
			'@typescript-eslint/restrict-template-expressions': ['error', { allowNumber: true }],
			'@typescript-eslint/no-misused-promises': [
				'error',
				{ checksVoidReturn: { attributes: false } }
			],
			'@typescript-eslint/no-shadow': 'error',
			// Property signatures are checked contravariantly under strictFunctionTypes; methods are not.
			'@typescript-eslint/method-signature-style': 'error',
			'@typescript-eslint/no-empty-function': ['error', { allow: ['arrowFunctions'] }],
			'@typescript-eslint/prefer-nullish-coalescing': [
				'error',
				{ ignorePrimitives: { string: true, boolean: true } }
			],
			eqeqeq: ['error', 'smart'],
			'no-implicit-coercion': ['error', { allow: ['!!'] }],
			'no-param-reassign': 'error',
			'no-console': ['error', { allow: ['warn', 'error'] }]
		}
	},
	{
		files: ['**/*.vue'],
		languageOptions: {
			parserOptions: { parser: ts.parser }
		},
		rules: {
			// Vue's BooleanKey types optional boolean props as boolean, so autofixing deletes reactive prop defaults.
			'@typescript-eslint/no-useless-default-assignment': 'off',
			'vue/block-lang': ['error', { script: { lang: 'ts' } }],
			'vue/block-order': ['error', { order: ['script', 'template', 'style'] }],
			'vue/component-api-style': ['error', ['script-setup']],
			'vue/component-name-in-template-casing': [
				'error',
				'PascalCase',
				{ registeredComponentsOnly: false, ignores: ['pwa-install'] }
			],
			'vue/define-emits-declaration': ['error', 'type-literal'],
			'vue/define-macros-order': [
				'error',
				{
					order: ['defineOptions', 'defineModel', 'defineProps', 'defineEmits', 'defineSlots'],
					defineExposeLast: true
				}
			],
			'vue/define-props-declaration': ['error', 'type-based'],
			'vue/define-props-destructuring': 'error',
			'vue/enforce-style-attribute': ['error', { allow: ['scoped'] }],
			'vue/html-button-has-type': 'error',
			'vue/no-empty-component-block': 'error',
			'vue/no-required-prop-with-default': ['error', { autofix: false }],
			'vue/no-template-target-blank': 'error',
			'vue/no-undef-components': ['error', { ignorePatterns: ['RouterLink', 'RouterView'] }],
			'vue/no-undef-properties': 'error',
			'vue/no-unused-emit-declarations': 'error',
			'vue/no-unused-properties': 'error',
			'vue/no-unused-refs': 'error',
			'vue/no-use-v-else-with-v-for': 'error',
			'vue/no-useless-mustaches': 'error',
			'vue/no-useless-v-bind': 'error',
			'vue/no-v-text': 'error',
			'vue/padding-line-between-blocks': ['error', 'always'],
			'vue/prefer-define-options': 'error',
			'vue/prefer-separate-static-class': 'error',
			'vue/prefer-true-attribute-shorthand': 'error',
			'vue/prefer-use-template-ref': 'error',
			'vue/require-typed-ref': 'error',
			'vue/v-on-event-hyphenation': ['error', 'always', { autofix: true }],
			'no-restricted-imports': [
				'error',
				{
					paths: [
						{
							name: '#lib/api/generated/index.js',
							allowTypeImports: true,
							message:
								'Use TanStack Query helpers from #lib/api/generated/@tanstack/vue-query.gen.js in components.'
						},
						{
							name: '#lib/api/generated/sdk.gen.js',
							allowTypeImports: true,
							message:
								'Use TanStack Query helpers from #lib/api/generated/@tanstack/vue-query.gen.js in components.'
						},
						{
							name: 'vue',
							importNames: ['proxyRefs'],
							message:
								'Pass useQuery and useInfiniteQuery results directly to useQueryView and PagedList.'
						}
					]
				}
			],
			'vuejs-accessibility/anchor-has-content': ['error', { accessibleChildren: ['GuideCard'] }],
			'vuejs-accessibility/label-has-for': ['error', { required: { some: ['nesting', 'id'] } }]
		}
	},
	{
		files: ['src/**/*.{ts,vue}'],
		ignores: ['**/*.test.ts'],
		languageOptions: { globals: globals.browser },
		rules: {
			// Generated mutation helpers return plain options, but UseMutationOptions also allows getters.
			'@typescript-eslint/no-misused-spread': 'off',
			'no-restricted-imports': [
				'error',
				{
					paths: [
						{
							name: 'vue',
							importNames: ['proxyRefs'],
							message:
								'Pass useQuery and useInfiniteQuery results directly to useQueryView and PagedList.'
						}
					]
				}
			],
			complexity: ['error', 10],
			'max-depth': ['error', 3],
			'max-params': ['error', 4],
			'max-lines-per-function': ['error', { max: 60, skipBlankLines: true, skipComments: true }]
		}
	},
	{
		files: ['src/**/*.test.ts'],
		extends: [vitest.configs.recommended],
		rules: {
			'@typescript-eslint/no-empty-function': 'off'
		}
	},
	{
		files: ['e2e/**/*.ts'],
		extends: [playwright.configs['flat/recommended']],
		languageOptions: {
			globals: { ...globals.node, ...globals.browser }
		},
		// page.evaluate callbacks run in the browser and take their outer values as same-named args.
		rules: {
			'@typescript-eslint/no-shadow': 'off',
			'@typescript-eslint/no-empty-function': 'off'
		}
	},
	{
		files: ['e2e/gallery/**/*.ts'],
		rules: {
			'playwright/expect-expect': 'off',
			'playwright/no-networkidle': 'off'
		}
	},
	{
		files: ['worker/**/*.ts'],
		languageOptions: {
			globals: { ...globals.serviceworker }
		}
	},
	{
		files: ['**/*.{js,mjs,cjs}'],
		extends: [ts.configs.disableTypeChecked],
		languageOptions: {
			globals: { ...globals.node }
		}
	},
	...(await oxlint.buildFromConfigFile(path.resolve(import.meta.dirname, '.oxlintrc.json'))),
	prettier
);
