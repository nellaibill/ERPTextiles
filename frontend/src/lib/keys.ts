/** True while a dialog is on screen: shortcut keys then belong to the dialog, not the page behind it. */
export const dialogOpen = () =>
  Array.from(document.querySelectorAll('.ant-modal-wrap, .ant-drawer-open')).some((el) => el.getClientRects().length > 0)

/** Ctrl+S (or ⌘S on a Mac). */
export const isSaveKey = (e: KeyboardEvent) => (e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 's'
