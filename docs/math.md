# Transcript mathematics

AgentGrid renders mathematics locally using native Avalonia controls. No browser,
JavaScript, external service, downloaded font, reflection, or runtime code generation
is involved. The implementation is compatible with offline and Native AOT deployments.

Use `$expression$` or `\(expression\)` for inline mathematics, and `$$expression$$`
or `\[expression\]` for a separate display expression. Backtick code spans and
backtick or tilde fences retain literal delimiters. Escaped dollars remain literal.
User requests and code transcript entries retain their existing unformatted behavior.

Supported syntax includes nested brace groups, `\frac{numerator}{denominator}`,
`\sqrt{radicand}`, superscripts (`x^{2}`), subscripts (`a_i`), Greek letters,
common operators, relations, arrows, sums, products, and integrals. The explicit
symbol allowlist is in `MathSymbols.cs`. Macros, environments, file access,
HTML, links, and unknown commands inside expressions are unsupported; the complete
original expression is shown instead of a partial or misleading rendering.

Every rendered message has a **Message source** expander containing its exact,
selectable original text. Expressions expose their LaTeX through accessibility
names and hover tips. Native glyphs and fraction/root rules inherit foreground
colors. Display expressions scroll horizontally when needed. Prose and inline
expressions wrap together. Markdown headings, lists, quotations, tables, inline
styles, and navigable links remain available in mixed math messages. Unchanged
Markdown blocks are retained as an agent streams its answer; ordinary text takes
a fast delimiter check before any mathematics parsing.

Rendering is enabled by default. The inherited `MathView.RenderMathProperty` can
be set on the application window with `MathView.SetRenderMath(window, enabled)`.
Changing it updates existing transcript controls; disabled rendering keeps source
delimiters visible. This property is independent of control interaction enablement.

Limits are 100,000 characters per document, 256 parsed fragments, 4,096 characters
and 1,024 atoms per expression, and 24 levels of nesting. Exceeding a limit preserves
source. Parsing never executes expression contents or attempts network access.
