// Run against an isolated --qa-remote --qa-link process after remote-qa-access.json
// appears. Use the same CHILIMUSIC_DATA directory. Requires playwright-core and Edge.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { chromium } = require("playwright-core");

const root = path.resolve(process.env.CHILIMUSIC_DATA);
const access = fs.readFileSync(path.join(root, "remote-qa-access.json"), "utf8");
const { Port, Code } = JSON.parse(access.replace(/^\uFEFF/, ""));
assert(Number.isInteger(Port) && Port > 0 && Port <= 65535);
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));

async function run() {
  const browser = await chromium.launch({ channel: "msedge", headless: true });
  try {
    const page = await browser.newPage({
      viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true,
    });
    const errors = [];
    page.on("pageerror", e => errors.push(e.message));
    page.on("response", r => {
      if (r.status() >= 400) errors.push([new URL(r.url()).pathname, r.status()]);
    });
    page.setDefaultTimeout(10000);
    const cdp = await page.context().newCDPSession(page);
    const touch = (type, y) => cdp.send("Input.dispatchTouchEvent", {
      type: "touch" + type, touchPoints: y == null ? [] : [{ x: 138, y, id: 0 }],
    });
    await page.goto("http://127.0.0.1:" + Port);
    await page.fill("#code", Code);
    await page.click("#pair-button");
    await page.waitForSelector("#strip button");
    const read = () => page.evaluate(async () => {
      const data = await api("/api/state"), style = getComputedStyle(document.body);
      return {
        phone: pan, desktop: data.wall.offset / data.wall.cells, held: !!drag,
        title: data.current.title, count: data.queueTotal, paused: data.wall.paused,
        tones: data.wall.tones, height: strip.getBoundingClientRect().height,
        colors: ["base", "top", "light", "low"].map(k => style.getPropertyValue("--wall-" + k).trim()),
        covered: [100, 260, 420, 550].every(y => document.elementFromPoint(138, y)?.closest("#strip button")),
      };
    });
    if (!(await read()).paused) await page.tap("#wall-pause");
    await wait(1700);
    const start = await read();
    assert.deepEqual(start.colors, start.tones);
    await page.screenshot({ path: path.join(root, "touch-before.png") });

    async function swipe(y, end, cancel = false) {
      const before = await read();
      await touch("Start", y);
      for (let i = 1; i <= 14; i++) {
        await touch("Move", y + (end - y) * i / 14);
        await wait(18);
      }
      assert((await read()).held, "tile capture loss interrupted the drag");
      await touch(cancel ? "Cancel" : "End");
      await wait(300);
      const after = await read();
      assert(!after.held && after.covered);
      assert.equal(after.title, start.title);
      assert(Math.abs(after.phone - before.phone - (y - end) / before.height) < .01);
      assert(Math.abs(after.desktop - after.phone) < .01);
      return after;
    }
    await swipe(538, 187);
    await page.route("**/api/wall?panel=*", async route => {
      await wait(240);
      await route.continue();
    });
    await swipe(570, 160);
    await swipe(570, 160, true);
    const last = await swipe(160, 570);
    await wait(1550);
    assert(Math.abs((await read()).phone - last.phone) < .01, "wall snapped back");
    const choice = await page.evaluate(() => {
      for (let y = 110; y < 550; y += 80) {
        const title = document.elementFromPoint(138, y)?.closest("#strip button")?.textContent;
        if (title && title !== state.current.title) return { y, title };
      }
    });
    assert(choice);
    await page.touchscreen.tap(138, choice.y);
    await wait(2900);
    const next = await read();
    assert.equal(next.title, choice.title);
    assert.equal(next.count, start.count);
    assert.deepEqual(next.colors, next.tones);
    assert.notDeepEqual(next.tones, start.tones);
    await page.screenshot({ path: path.join(root, "touch-screen.png") });
    await page.tap("#wall-pause");
    let moving=await read();
    for(let n=0;n<25 && (moving.paused || Math.abs(moving.phone-last.phone)<.001);n++){
      await wait(200); moving=await read();
    }
    assert(!moving.paused && Math.abs(moving.phone - last.phone) > .001);
    await touch("Start", 512);
    await touch("Move", 432);
    await wait(50);
    await touch("Move", 341);
    await wait(100);
    const held = await read();
    await touch("End");
    assert(held.held && Math.abs(held.phone - moving.phone - 171 / moving.height) < .04);
    await page.setViewportSize({ width: 360, height: 740 });
    await wait(450);
    await page.screenshot({ path: path.join(root, "touch-compact.png") });
    await page.tap("#wall-locate");
    await wait(1100);
    const located=await read();
    assert(Math.abs(located.phone-located.desktop)<.08);
    await page.tap('#deck [data-position="1"]');
    await page.waitForFunction(()=>state.seat===1);
    await page.evaluate(()=>{
      const bar=$("wall-seek");bar.value=14;
      bar.dispatchEvent(new Event("input"));
    });
    await page.waitForSelector("#seek-preview");
    assert.equal(await page.textContent("#seek-preview b"),"0:14");
    await page.evaluate(()=>$("wall-seek").dispatchEvent(new Event("pointercancel")));
    await page.tap("#pool-open");
    await page.waitForSelector("#tidal-room .water");
    await wait(1600);
    await page.screenshot({path:path.join(root,"pool-mobile.png")});
    assert.equal(await page.locator("#tidal-room button:visible").count(),2);
    await page.tap('[data-do="more"]');
    await page.waitForSelector("#pool-options");
    await page.tap('[data-do="speed"]');
    assert.equal(await page.getAttribute('[data-do="speed"]',"aria-pressed"),"true");
    await page.tap('[data-do="speed"]');
    await page.screenshot({path:path.join(root,"pool-options.png")});
    await page.touchscreen.tap(145,405);
    await page.waitForSelector("#pool-options",{state:"hidden"});
    assert.equal(await page.inputValue(".depth input"),"0");
    await touch("Start",400);await touch("Move",345);await touch("Move",239);await touch("End");
    await page.waitForFunction(()=>Math.abs(state.wall.pool?.frame?.y||0)>.5);
    await page.tap('[data-do="locate"]');
    await page.waitForFunction(()=>document.querySelector(".depth input").value==="1000",null,{timeout:18000});
    await wait(1500);
    assert.equal(await page.textContent("#tidal-room .song"),choice.title);
    assert.equal(await page.evaluate(()=>state.wall.pool.frame.level),1);
    await page.screenshot({path:path.join(root,"pool-mobile-up.png")});
    await touch("Start",173);await touch("Move",315);await touch("Move",475);await touch("End");
    await page.waitForFunction(()=>state.wall.pool?.frame?.level===0);
    await page.waitForFunction(()=>document.querySelector(".depth input").value==="0");
    const field=await page.locator(".water").boundingBox();
    await page.touchscreen.tap(field.width/2-63,field.height/2-159);
    await page.waitForFunction(name=>state.current?.title!==name && state.playing,choice.title);
    assert.equal((await read()).count,start.count);
    await page.tap('[data-do="wall"]');
    await page.waitForSelector("#strip button");
    assert.deepEqual(errors, []);
    console.log("PASS: pool touch, sync, lift, sink, locate, seek preview, quick seat");
    console.log("PASS: touch capture, distance, cancellation, delayed panels, sync, playback, colours, drift");
  } finally {
    await browser.close();
  }
}

run().catch(error => { console.error(error); process.exitCode = 1; })
  .finally(() => fs.writeFileSync(path.join(root, "done"), ""));
