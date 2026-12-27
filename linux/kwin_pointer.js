// Executed by KWin, not by a browser. Only logical cursor coordinates leave KWin.
// One outstanding call at a time; if motion continues, send the newest point
// after acknowledgement rather than queuing hundreds of stale mouse events.
var receiver = "__RECEIVER__";
var inFlight = false;
var lastX = null;
var lastY = null;

function sendCursor() {
    if (inFlight) return;
    var point = workspace.cursorPos;
    var x = String(point.x);
    var y = String(point.y);
    if (x === lastX && y === lastY) return;
    lastX = x;
    lastY = y;
    inFlight = true;
    callDBus(receiver, "/org/catcursor/Pointer", "org.catcursor.Pointer",
             "Position", x, y, function () {
        inFlight = false;
        sendCursor();
    });
}

workspace.cursorPosChanged.connect(sendCursor);
sendCursor();
