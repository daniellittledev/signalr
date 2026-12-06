// Drives the jQuery client in headless Chromium against a running server.
// Usage: node run-jquery-client.js <baseUrl> <transport>...
// Prints one JSON line per scenario and exits with 1 if any check failed.
"use strict";

const { chromium } = require("playwright");

(async () => {
    const [baseUrl, ...transports] = process.argv.slice(2);
    const browser = await chromium.launch();
    let failed = false;

    try {
        for (const transport of transports) {
            for (const scenario of ["runHubScenario", "runPersistentConnectionScenario"]) {
                const page = await browser.newPage();
                const consoleErrors = [];
                page.on("pageerror", error => consoleErrors.push(String(error)));

                let results;
                try {
                    await page.goto(baseUrl + "/browser/jquery-client-test.html");
                    results = await page.evaluate(([fn, t]) => window[fn](t), [scenario, transport]);
                } catch (error) {
                    results = [{ name: "scenario completed", ok: false, actual: String(error) }];
                }

                if (consoleErrors.length) {
                    results.push({ name: "no page errors", ok: false, actual: consoleErrors });
                }

                const ok = results.every(r => r.ok);
                failed = failed || !ok;
                console.log(JSON.stringify({ transport, scenario, ok, results }));
                await page.close();
            }
        }
    } finally {
        await browser.close();
    }

    process.exit(failed ? 1 : 0);
})().catch(error => {
    console.error(error);
    process.exit(2);
});
