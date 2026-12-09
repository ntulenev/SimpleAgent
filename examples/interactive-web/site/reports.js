document.getElementById("year").addEventListener("change", async event => {
    const year = event.target.value;
    const reports = await (await fetch("catalog.json")).json();
    const entry = reports[year];
    const output = document.getElementById("report");
    output.replaceChildren();
    if (entry) {
        const link = document.createElement("a");
        link.href = entry.file;
        link.textContent = entry.label;
        output.append(link);
    }
});
