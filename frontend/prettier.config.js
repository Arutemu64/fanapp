import { fileURLToPath } from 'node:url';

export default {
	useTabs: true,
	singleQuote: true,
	trailingComma: 'none',
	printWidth: 100,
	endOfLine: 'lf',
	// Editors may start Prettier from the repository root.
	plugins: [fileURLToPath(import.meta.resolve('prettier-plugin-tailwindcss'))],
	tailwindStylesheet: './src/app.css'
};
