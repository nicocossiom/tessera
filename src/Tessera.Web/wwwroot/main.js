import { dotnet } from "./_framework/dotnet.js";

let changed = false;
window.addEventListener("beforeunload", event => {
    if (changed) { event.preventDefault(); event.returnValue = true; }
});
globalThis.tessera = {
    dirty(value) { changed = value; },
    open() {
        return new Promise((resolve, reject) => {
            const input = document.createElement("input");
            input.type = "file";
            input.accept = ".canvas,.json";
            input.oncancel = () => resolve("");
            input.onchange = () => input.files[0].text().then(resolve, reject);
            input.click();
        });
    },
    download(filename, text, type) {
        const a = document.createElement("a");
        a.href = URL.createObjectURL(new Blob([text], {type}));
        a.download = filename;
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 30000);
    }
};
const loading = document.getElementById("loading");
try {
    const runtime = await dotnet.create();
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
    loading.remove();
} catch (error) {
    loading.textContent = "Tessera could not start. Reload to try again.";
    console.error(error);
}
