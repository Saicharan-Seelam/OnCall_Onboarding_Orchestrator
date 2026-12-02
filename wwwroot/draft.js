// Shared helpers for onboarding drafts: listing, Markdown rendering, section extraction and downloads.
(function () {
  function escHtml(s) { return s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;"); }

  function mdInline(s) {
    // Code spans are protected first so bold/italic markers around them still apply.
    const codes = [];
    const text = escHtml(s.replace(/`([^`]+)`/g, (_, c) => { codes.push(c); return `\u0001${codes.length - 1}\u0002`; }));
    return text
      .replace(/\*\*(.+?)\*\*/g, "<strong>$1</strong>")
      .replace(/(^|[\s(])_(.+?)_(?=[\s).,;:]|$)/g, "$1<em>$2</em>")
      .replace(/\u0001(\d+)\u0002/g, (_, i) => `<code>${escHtml(codes[+i])}</code>`);
  }

  function mdTable(rows) {
    const cells = r => r.trim().replace(/^\||\|$/g, "").replace(/\\\|/g, "\u0000").split("|").map(c => c.trim().replace(/\u0000/g, "|"));
    const body = rows.filter((r, i) => !(i === 1 && /^\|[\s:|-]+\|$/.test(r.trim())));
    const [head, ...rest] = body;
    return `<div class="table-wrap"><table><thead><tr>${cells(head).map(c => `<th>${mdInline(c)}</th>`).join("")}</tr></thead><tbody>${rest.map(r => `<tr>${cells(r).map(c => `<td>${mdInline(c)}</td>`).join("")}</tr>`).join("")}</tbody></table></div>`;
  }

  // Minimal Markdown renderer for the drafts this tool generates (headings, lists, tables, quotes, code).
  function renderMarkdown(md) {
    const lines = md.replace(/\r/g, "").split("\n");
    const stack = [];
    let html = "", i = 0, m;
    const closeLists = (level = 0) => { while (stack.length > level) html += `</li></${stack.pop()}>`; };
    const isItem = l => /^(\s*)([-*]|\d+\.)\s+/.test(l);
    while (i < lines.length) {
      const line = lines[i];
      if (/^\s*```/.test(line)) {
        const buf = []; i++;
        while (i < lines.length && !/^\s*```/.test(lines[i])) buf.push(lines[i++].replace(/^ {3}/, ""));
        i++;
        html += `<pre><code>${escHtml(buf.join("\n"))}</code></pre>`;
        continue;
      }
      if ((m = line.match(/^(#{1,4})\s+(.*)$/))) { closeLists(); html += `<h${m[1].length}>${mdInline(m[2])}</h${m[1].length}>`; i++; continue; }
      if (/^\|/.test(line)) { closeLists(); const rows = []; while (i < lines.length && /^\|/.test(lines[i])) rows.push(lines[i++]); html += mdTable(rows); continue; }
      if ((m = line.match(/^>\s?(.*)$/))) { closeLists(); html += `<blockquote>${mdInline(m[1])}</blockquote>`; i++; continue; }
      if ((m = line.match(/^(\s*)([-*]|\d+\.)\s+(.*)$/))) {
        const level = Math.floor(m[1].length / 2) + 1, type = /\d/.test(m[2]) ? "ol" : "ul";
        if (stack.length < level) { html += type === "ol" ? `<ol start="${parseInt(m[2], 10)}">` : "<ul>"; stack.push(type); }
        else { closeLists(level); html += "</li>"; }
        html += `<li>${mdInline(m[3])}`; i++; continue;
      }
      if (!line.trim()) { i++; if (!(i < lines.length && (isItem(lines[i]) || (stack.length && /^\s+```/.test(lines[i]))))) closeLists(); continue; }
      if (stack.length && /^\s{2,}\S/.test(line)) { html += `<br>${mdInline(line.trim())}`; i++; continue; }
      closeLists(); html += `<p>${mdInline(line)}</p>`; i++;
    }
    closeLists();
    return html;
  }

  /** Splits a draft into its title and "## n. Title" sections, each with "### " subsections. */
  function parseDraft(md) {
    const text = md.replace(/\r/g, "");
    const title = (text.match(/^#\s+(.*)$/m) || [, "Onboarding draft"])[1];
    const generated = (text.match(/\*\*Generated:\*\*\s*(.*)$/m) || [, ""])[1];
    const sections = [];
    const parts = text.split(/^## /m).slice(1);
    for (const part of parts) {
      const nl = part.indexOf("\n");
      const heading = (nl < 0 ? part : part.slice(0, nl)).trim();
      const body = nl < 0 ? "" : part.slice(nl + 1);
      const num = (heading.match(/^(\d+)\./) || [, ""])[1];
      const subs = body.split(/^### /m);
      sections.push({
        num, heading, title: heading.replace(/^\d+\.\s*/, ""), body,
        intro: subs[0],
        subsections: subs.slice(1).map(s => { const i = s.indexOf("\n"); return { heading: s.slice(0, i).trim(), body: s.slice(i + 1) }; }),
      });
    }
    return { title, generated, sections, find: re => sections.find(s => re.test(s.title)) };
  }

  async function listDrafts() {
    const r = await fetch("/api/drafts");
    return r.ok ? await r.json() : [];
  }

  async function fetchDraft(name) {
    const r = await fetch(`/api/drafts/${encodeURIComponent(name)}`);
    if (!r.ok) throw new Error("Draft not available.");
    return await r.text();
  }

  function draftLabel(d) { return `${d.name.replace(/^onboarding-draft-/, "").replace(/\.md$/, "")} · ${new Date(d.created).toLocaleString()}`; }

  function downloadMarkdown(name) { location.href = `/api/drafts/${encodeURIComponent(name)}?download=true`; }

  async function downloadHtml(name) {
    const md = await fetchDraft(name);
    const css = await (await fetch("site.css")).text();
    const doc = `<!doctype html><html lang="en"><head><meta charset="utf-8"><title>${escHtml(parseDraft(md).title)}</title><style>${css}\nbody{padding:32px}.draft-doc{max-height:none;border:0;padding:0}</style></head><body><div class="draft-doc">${renderMarkdown(md)}</div></body></html>`;
    const a = document.createElement("a");
    a.href = URL.createObjectURL(new Blob([doc], { type: "text/html" }));
    a.download = name.replace(/\.md$/, ".html");
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 2000);
  }

  window.Drafts = { escHtml, mdInline, renderMarkdown, parseDraft, listDrafts, fetchDraft, draftLabel, downloadMarkdown, downloadHtml };
})();
