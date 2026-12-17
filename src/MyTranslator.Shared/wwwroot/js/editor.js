// 浏览器只处理原生事件与焦点，快捷键和草稿逻辑交给组件。
window.mtEditor = {
    selection() {
        const field = document.activeElement;
        return field?.matches('input,textarea') && field.selectionStart !== null
            ? field.value.slice(field.selectionStart, field.selectionEnd) : window.getSelection().toString();
    },
    caret(panel, index) {
        const field = panel.querySelectorAll('.gap-input textarea:not([aria-hidden="true"]),.gap-input input')[index];
        return field ? [field.selectionStart, field.selectionEnd] : [];
    },
    focusGap(panel) {
        const field = panel.querySelector('.mt-seg-input textarea, .mt-seg-input input');
        if (field && field !== document.activeElement) field.focus();
    },
    // 虚拟行可能尚未挂载。按已测表高预定位，待行挂载后避开固定表头。
    reveal(id, index, count) {
        const root = document.getElementById(id);
        const table = root?.querySelector('.mt-seg-list table');
        if (!table || !count || index < 0) return;
        const view = table.parentElement;
        const head = table.tHead;
        root.mtReveal?.disconnect();
        const align = () => {
            const row = table.querySelector('.mt-seg-row-current');
            if (!row) return false;
            const rect = row.getBoundingClientRect();
            const bounds = view.getBoundingClientRect();
            const top = bounds.top + head.offsetHeight;
            if (rect.top < top) view.scrollTop += rect.top - top;
            else if (rect.bottom > bounds.bottom) view.scrollTop += rect.bottom - bounds.bottom;
            return true;
        };
        root.mtResize?.disconnect();
        root.mtResize = new ResizeObserver(() => {
            if (view.clientHeight && view.clientWidth) align();
        });
        root.mtResize.observe(view);
        if (align()) return;
        const observer = root.mtReveal = new MutationObserver(() => {
            if (align()) observer.disconnect();
        });
        observer.observe(table, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
        view.scrollTop = index * (table.offsetHeight - head.offsetHeight) / count;
    },
    attach(id) {
        const root = document.getElementById(id);
        if (!root || root.mtEditorKey) return;
        root.mtEditorKey = e => {
            const input = e.target.closest('input,textarea,[contenteditable="true"]');
            if ((e.ctrlKey && ['s', 'Enter'].includes(e.key === 'S' ? 's' : e.key)) || e.key === 'F2' ||
                (!input && ['ArrowUp', 'ArrowDown', '?'].includes(e.key))) e.preventDefault();
        };
        root.addEventListener('keydown', root.mtEditorKey);
    },
    detach(id) {
        const root = document.getElementById(id);
        root?.mtReveal?.disconnect();
        root?.mtResize?.disconnect();
        if (root?.mtEditorKey) root.removeEventListener('keydown', root.mtEditorKey);
        if (root) delete root.mtEditorKey;
        if (root?.mtSplit) {
            const { divider, onDown, onMove, onUp } = root.mtSplit;
            divider.removeEventListener('pointerdown', onDown);
            divider.removeEventListener('pointermove', onMove);
            divider.removeEventListener('pointerup', onUp);
            divider.removeEventListener('pointercancel', onUp);
            delete root.mtSplit;
        }
        document.body.classList.remove('mt-split-dragging');
    }
};

// Splitter drag: live CSS-variable updates stay in JS for smoothness; the final
// ratio is reported to Blazor once per gesture for clamping and persistence.
// Returns true when listeners are (or already were) attached; the caller retries
// while the editor still shows the loading skeleton, where no divider exists yet.
window.mtEditor.initSplit = function (id, dotNetRef) {
    const root = document.getElementById(id);
    if (!root) return false;
    if (root.mtSplit) return true;
    const divider = root.querySelector('.mt-split-divider');
    if (!divider) return false;
    let dragging = false;
    const currentRatio = () => {
        const raw = parseFloat(root.style.getPropertyValue('--mt-split')) / 100;
        return Number.isFinite(raw) && raw > 0 ? raw : 0.5;
    };
    const onDown = e => {
        if (!divider.isConnected) return;
        e.preventDefault();
        dragging = true;
        divider.setPointerCapture?.(e.pointerId);
        document.body.classList.add('mt-split-dragging');
    };
    const onMove = e => {
        if (!dragging) return;
        const rect = root.getBoundingClientRect();
        if (rect.width <= 0) return;
        const ratio = Math.min(0.8, Math.max(0.2, (e.clientX - rect.left) / rect.width));
        root.style.setProperty('--mt-split', (ratio * 100).toFixed(2) + '%');
        divider.setAttribute('aria-valuenow', String(Math.round(ratio * 100)));
    };
    const onUp = () => {
        if (!dragging) return;
        dragging = false;
        document.body.classList.remove('mt-split-dragging');
        dotNetRef.invokeMethodAsync('OnSplitDragged', currentRatio());
    };
    divider.addEventListener('pointerdown', onDown);
    divider.addEventListener('pointermove', onMove);
    divider.addEventListener('pointerup', onUp);
    divider.addEventListener('pointercancel', onUp);
    root.mtSplit = { divider, onDown, onMove, onUp };
    return true;
};
