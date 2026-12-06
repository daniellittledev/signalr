// Exercises the jQuery client the way an existing frontend does. Runs inside the browser page.
(function ($) {
    "use strict";

    function promise(jqueryPromise) {
        return new Promise(function (resolve, reject) {
            jqueryPromise.done(resolve).fail(reject);
        });
    }

    function withTimeout(p, what) {
        return Promise.race([
            p,
            new Promise(function (_, reject) {
                setTimeout(function () { reject(new Error("Timed out: " + what)); }, 15000);
            })
        ]);
    }

    function emulateBrowserFor(transport) {
        if (transport === "foreverFrame") {
            // The client only uses Forever Frame on browsers without EventSource (Internet Explorer)
            window.EventSource = undefined;
        }
    }

    function check(results, name, condition, actual) {
        results.push({ name: name, ok: !!condition, actual: actual === undefined ? null : actual });
    }

    window.runHubScenario = async function (transport) {
        var results = [];
        var hub = $.connection.e2eHub;
        var received = [];
        var waiters = [];

        hub.client.received = function (message) {
            received.push(message);
            waiters.splice(0).forEach(function (w) { w(); });
        };

        function waitForReceived(count) {
            return withTimeout(new Promise(function (resolve) {
                (function test() {
                    if (received.length >= count) { resolve(); } else { waiters.push(test); }
                })();
            }), "client callback");
        }

        emulateBrowserFor(transport);
        var options = transport === "auto" ? {} : { transport: transport };
        await withTimeout(promise($.connection.hub.start(options)), "start");
        check(results, "transport", transport === "auto" ? $.connection.hub.transport.name === "webSockets" : $.connection.hub.transport.name === transport, $.connection.hub.transport.name);

        check(results, "echo", (await withTimeout(promise(hub.server.echo("hello")), "echo")) === "hello");

        var person = await withTimeout(promise(hub.server.echoPerson({ Name: "Ada", Age: 36, Born: "1815-12-10T00:00:00" })), "echoPerson");
        check(results, "complex objects", person.Name === "Ada" && person.Age === 36 && person.Born === "1815-12-10T00:00:00", person);

        await withTimeout(promise(hub.server.sendToCaller("callback")), "sendToCaller");
        await waitForReceived(1);
        check(results, "server to client", received[0] === "callback", received);

        hub.state.counter = 1;
        await withTimeout(promise(hub.server.incrementState()), "incrementState");
        check(results, "state", hub.state.counter === 2, hub.state.counter);

        var progress = [];
        var progressResult = await withTimeout(promise(hub.server.reportProgress(3).progress(function (value) { progress.push(value); })), "reportProgress");
        check(results, "progress", progressResult === "done" && progress.every(function (v, i) { return v === i + 1; }), progress);

        var error = await withTimeout(new Promise(function (resolve) {
            hub.server.throwHubException().done(function () { resolve(null); }).fail(resolve);
        }), "throwHubException");
        check(results, "hub exception", error && error.message === "hub failure" && error.source === "HubException" && error.data.Code === 42,
              error && { message: error.message, source: error.source, data: error.data });

        var group = "group-" + Math.random();
        await withTimeout(promise(hub.server.joinGroup(group)), "joinGroup");
        await withTimeout(promise(hub.server.sendToGroup(group, "to group")), "sendToGroup");
        await waitForReceived(2);
        check(results, "groups", received[1] === "to group", received);

        $.connection.hub.stop();
        return results;
    };

    window.runPersistentConnectionScenario = async function (transport) {
        var results = [];
        var connection = $.connection("/echo");
        var received = new Promise(function (resolve) { connection.received(resolve); });

        emulateBrowserFor(transport);
        var options = transport === "auto" ? {} : { transport: transport };
        await withTimeout(promise(connection.start(options)), "start persistent connection");
        connection.send("raw over " + transport);

        check(results, "persistent connection echo", (await withTimeout(received, "persistent connection receive")) === "raw over " + transport);

        connection.stop();
        return results;
    };
}(window.jQuery));
