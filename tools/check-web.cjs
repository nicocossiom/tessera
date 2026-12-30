const { chromium } = require("playwright");

(async () => {
    const browser = await chromium.launch();
    try {
        const page = await browser.newPage();
        page.on("pageerror", error => console.error(error));
        page.on("console", message => console.log(message.text()));
        await page.goto("http://127.0.0.1:8765/");
        await page.locator("#loading").waitFor({ state: "detached", timeout: 60000 });
        await page.locator("#app canvas").first().waitFor({ state: "visible" });
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
