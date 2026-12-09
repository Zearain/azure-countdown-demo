// Outside-click dismissal and scroll prevention for the docked date picker popup (see Pages/Home.razor).
// Not fingerprinted: nginx must not cache this file long-term.
window.pickerDismiss = (() => {
    const handlers = new WeakMap();
    const scrollKeys = new Set(["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "PageUp", "PageDown"]);

    return {
        // Calls dotNetRef.ClosePicker() on a press outside fieldElement, and stops arrow/Page keys inside the day grid from scrolling the page.
        attach(fieldElement, dotNetRef) {
            this.detach(fieldElement);
            const onPointerDown = event => {
                if (!fieldElement.contains(event.target)) {
                    dotNetRef.invokeMethodAsync("ClosePicker").catch(() => { });
                }
            };
            const onKeyDown = event => {
                if (scrollKeys.has(event.key) && event.target instanceof Element && event.target.closest('[role="grid"]')) {
                    event.preventDefault();
                }
            };
            document.addEventListener("pointerdown", onPointerDown, true);
            document.addEventListener("keydown", onKeyDown, true);
            handlers.set(fieldElement, { onPointerDown, onKeyDown });
        },
        detach(fieldElement) {
            const registered = handlers.get(fieldElement);
            if (registered) {
                document.removeEventListener("pointerdown", registered.onPointerDown, true);
                document.removeEventListener("keydown", registered.onKeyDown, true);
                handlers.delete(fieldElement);
            }
        },
    };
})();
