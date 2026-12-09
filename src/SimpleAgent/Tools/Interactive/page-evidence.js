(find) => {
    const clean = text => (text || "").replace(/\s+/g, " ").trim();
    const visible = el => !el.closest('[hidden],[aria-hidden=true]') && el.checkVisibility({ visibilityProperty: true });
    const textOf = el => clean(el.innerText);
    const query = clean(find).toLowerCase();
    const lines = [];
    const controls = [];
    const matches = text => !query || text.toLowerCase().includes(query);
    for (const e of document.querySelectorAll('select,button,[role=button],[role=tab]')) {
        if (!visible(e) || controls.length >= 10) continue;
        const ids = (e.getAttribute("aria-labelledby") || "").split(/\s+/);
        const labelled = ids.map(id => document.getElementById(id)?.innerText).filter(Boolean).join(" ");
        const name = clean(labelled || e.getAttribute("aria-label") || e.labels?.[0]?.innerText ||
            (e.tagName === "SELECT" ? e.title : e.innerText) || "").slice(0, 120);
        if (!name) continue;
        const choices = e.tagName === "SELECT" ? Array.from(e.options).slice(0, 12).map(o => clean(o.label)).join(", ") : "";
        controls.push("Control · " + (e.tagName === "SELECT" ? "Select " : "Click ") + name +
            (choices ? " [" + choices.slice(0, 180) + "]" : ""));
    }
    for (const e of document.querySelectorAll('tr,a[href],p,li,dt,dd,output,[role=row],[role=status],h1,h2,h3,div,span')) {
        if (lines.length >= 12) break;
        if (!visible(e)) continue;
        if ((e.matches('div,span') && (e.children.length || e.closest('tr,a,button,select,[role=row]')))) continue;
        let text = textOf(e);
        if (!text) continue;
        if (e.matches('a[href]')) {
            if (!/^https:\/\//i.test(e.href) || e.href.length > 650 || !matches(text + " " + e.href)) continue;
            lines.push("Link · " + text.slice(0, 120) + " · " + e.href);
        } else if (matches(text)) {
            if (e.matches('tr,[role=row]')) {
                const cells = Array.from(e.querySelectorAll(':scope > td,:scope > th,:scope > [role=cell]'));
                if (cells.length) text = cells.filter(visible).map(textOf).join(" | ");
            }
            const offset = query ? Math.max(0, text.toLowerCase().indexOf(query) - 80) : 0;
            const start = Math.min(offset, Math.max(0, text.length - 300));
            lines.push("Evidence · " + (start ? "…" : "") + text.slice(start, start + 300));
        }
    }
    if (!lines.length) lines.push("No matching visible evidence.");
    const shown = [];
    let controlChars = 0;
    for (const control of controls) {
        if (controlChars + control.length > 720) break;
        shown.push(control);
        controlChars += control.length + 1;
    }
    return [...shown, ...lines];
}
