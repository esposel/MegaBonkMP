const { test } = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const vm = require("node:vm");

// Test the actual inline script against a minimal DOM without contacting Steam.
const html = readFileSync(join(__dirname, "../server/browser.html"), "utf8");
const script = html.match(/<script>([\s\S]+?)<\/script>/)[1];
const game = {
  lobby: "109212290963734529", host: "76561198000000000", version: "1.04",
  name: "Host", players: 1, max: 4, phase: "run", ping: 80, build: 21750826
};

function element() {
  return {
    children: [], value: "any", addEventListener() {}, getContext() { return { fillRect() {} }; },
    append(child) { this.children.push(child); },
    replaceChildren(...children) { this.children = children; },
    set innerHTML(value) { this.children = Array.from(value.matchAll(/<td>/g), element); }
  };
}

async function dashboard(servers) {
  const widgets = {};
  const context = {
    performance, AbortSignal, setInterval() {}, Option: class {},
    document: {
      querySelector: key => widgets[key] ??= element(),
      querySelectorAll: () => [],
      createElement: element
    },
    fetch: async () => ({ ok: true, json: async () => ({ servers }) })
  };
  vm.runInNewContext(script, context);
  await new Promise(resolve => setImmediate(resolve));
  widgets["#query"].value = "";
  widgets["#sort"].value = "ping";
  context.draw();
  return { widgets, context };
}

test("mid-run JOIN keeps both Steam IDs and never links full or legacy games", async () => {
  const { widgets, context } = await dashboard([game, { ...game, players: 4 }, { ...game, version: "1.02" }]);
  const links = widgets["#rows"].children.map(row => row.children[4].children[0]);
  assert.equal(links[0].href, `steam://joinlobby/3405340/${game.lobby}/${game.host}`);
  assert.equal(links[1].textContent, "FULL");
  assert.equal(links[1].href, undefined);
  assert.equal(links[2].href, undefined);
  widgets["#players"].value = "space";
  context.draw();
  assert.equal(widgets["#rows"].children.length, 1);
});

test("latency, player filter, empty results and network failure are distinct", async () => {
  const { widgets, context } = await dashboard([game, { ...game, name: "Fast", players: 2, ping: 15 }]);
  assert.equal(widgets["#rows"].children[0].children[0].textContent, "Fast");
  widgets["#players"].value = "1";
  context.draw();
  assert.equal(widgets["#rows"].children.length, 1);
  widgets["#players"].value = "3";
  context.draw();
  assert.match(widgets["#empty"].textContent, /filters/);
  context.fetch = async () => ({ ok: false });
  await context.load();
  assert.equal(widgets["#count"].textContent, "OFFLINE");
  assert.equal(widgets["#rows"].children.length, 0);
});
