// MudBlazor 8 renders the dialog role outside the component that receives user attributes.
export function observe(host) {
    function labelDialogs() {
        for (const dialog of host.querySelectorAll('[role="dialog"]:not([aria-labelledby]):not([aria-label])')) {
            const title = dialog.querySelector('.mud-dialog-title');
            if (!title || !dialog.id) continue;

            title.id ||= `${dialog.id}-title`;
            dialog.setAttribute('aria-labelledby', title.id);
            dialog.setAttribute('aria-modal', 'true');
        }
    }

    const observer = new MutationObserver(labelDialogs);
    observer.observe(host, { childList: true });
    labelDialogs();
    return observer;
}
