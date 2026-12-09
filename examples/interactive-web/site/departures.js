document.getElementById("day").addEventListener("change", async event => {
    const day = event.target.value;
    const board = await (await fetch("services.json")).json();
    const rows = (board[day] || []).map(cells => {
        const row = document.createElement("tr");
        for (const value of cells) row.insertCell().textContent = value;
        return row;
    });
    document.querySelector("tbody").replaceChildren(...rows);
});
