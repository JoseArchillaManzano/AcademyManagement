function preventClosingWhileSaving(event) {
    if (event.currentTarget.querySelector("fieldset[disabled]")) event.preventDefault();
}

export function showScheduleDialog(dialog) {
    dialog.addEventListener("cancel", preventClosingWhileSaving);
    if (!dialog.open) dialog.showModal();
    dialog.querySelector("h2")?.focus();
}

export function closeScheduleDialog(dialog) {
    if (dialog.open) dialog.close();
}
