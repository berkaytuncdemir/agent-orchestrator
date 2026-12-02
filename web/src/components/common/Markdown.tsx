import { memo } from 'react';
import ReactMarkdown from 'react-markdown';
import remarkGfm from 'remark-gfm';

/** Renders agent output (GitHub-flavoured markdown). Raw HTML is not rendered. */
function MarkdownComponent({ children }: { children: string }) {
  return (
    <div className="prose prose-invert prose-sm max-w-none prose-headings:font-semibold prose-headings:text-slate-100 prose-h1:text-base prose-h2:text-[15px] prose-h3:text-sm prose-p:text-slate-300 prose-a:text-sky-300 prose-strong:text-slate-100 prose-code:rounded prose-code:bg-surface-700 prose-code:px-1 prose-code:py-0.5 prose-code:text-[12px] prose-code:font-normal prose-code:text-sky-200 prose-code:before:content-none prose-code:after:content-none prose-pre:border prose-pre:border-surface-600 prose-pre:bg-surface-950 prose-th:text-slate-200 prose-td:text-slate-300 prose-li:text-slate-300 prose-hr:border-surface-600">
      <ReactMarkdown remarkPlugins={[remarkGfm]}>{children}</ReactMarkdown>
    </div>
  );
}

export const Markdown = memo(MarkdownComponent);
