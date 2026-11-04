// Esc hides an open help bubble (WCAG 1.4.13: content shown on hover or focus can be dismissed without
// moving the mouse or focus). It comes back on the next hover or focus change.
document.addEventListener("keydown", e => {
    if (e.key === "Escape") document.body.classList.add("help-dismissed");
});
for (const type of ["focusin", "mouseover"]) {
    document.addEventListener(type, e => {
        if (!document.body.classList.contains("help-dismissed")) return;
        if (type === "mouseover" && !e.target.closest?.(".help-tip")) return;
        document.body.classList.remove("help-dismissed");
    });
}

// Saves a file the server built (a report PDF or CSV) without leaving the page.
window.slsDownload = async (fileName, contentType, streamRef) => {
    const blob = new Blob([await streamRef.arrayBuffer()], { type: contentType });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    link.click();
    URL.revokeObjectURL(url);
};
