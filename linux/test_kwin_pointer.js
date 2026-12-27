// Test the compositor script without requiring a running KWin session.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
let changed;
let pending = [];
const workspace = {cursorPos: {x: -25, y: 20},
    cursorPosChanged: {connect(callback) { changed = callback; }}};
vm.runInNewContext(fs.readFileSync(__dirname + "/kwin_pointer.js", "utf8"), {
    workspace,
    callDBus(service, path, iface, method, x, y, callback) {
        assert.equal(method, "Position");
        pending.push({x,y,callback});
    }
});
assert.deepEqual([pending[0].x,pending[0].y], ["-25","20"]);
for (let i=0;i<100;i++) {
    workspace.cursorPos = {x:i,y:-i};
    changed();
}
assert.equal(pending.length,1,"motion must not flood the bus");
pending.shift().callback();
assert.equal(pending.length,1);
assert.deepEqual([pending[0].x,pending[0].y], ["99","-99"]);
pending.shift().callback();
assert.equal(pending.length,0,"no redundant acknowledgements");
workspace.cursorPos={x:400,y:250};
changed();
assert.equal(pending.length,1,"motion after idle must resume");
pending.shift().callback();
assert.equal(pending.length,0);
console.log("PASS: KWin pointer coalescing, latest position, idle/resume");
