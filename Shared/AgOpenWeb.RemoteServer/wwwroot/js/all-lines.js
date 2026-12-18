// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// Show all lines (fork only): the right bar's button shows every saved AB line and curve of the field, each as it
// was recorded, at any zoom. A tap picks the nearest one, which is highlighted with a box to use it or cancel.
// The lines come from the host once, when asked (`lines.request`, the AllLines frame); the host refuses with
// AutoSteer on, so nothing here steers anything: Use sends `track.pickAny`, the Tracks list's own way of
// choosing a line.

const ALL_LINES_TAP_PX = 32; // how near a finger must be to a line to pick it
const AllLines = {
  on: false,        // the view is showing
  waiting: false,   // asked for, not heard yet
  lines: [],        // { index, name, type, visible, active, points, draw } from the host
  pick: -1,         // the highlighted line (its place in `lines`), -1 none
  field: '',        // the field they belong to
};
const alEl = id => document.getElementById(id);

// The frame from the host (transport.js, core.js's handlers).
function allLinesArrived(list) {
  // A line the view draws is made once here: an AB line goes far past its ends, as the reference line does.
  for (const l of list) l.draw = extendAbLine(l.points);
  const was = AllLines.pick >= 0 ? AllLines.lines[AllLines.pick] : null;
  AllLines.lines = list;
  AllLines.pick = was ? list.findIndex(l => l.index === was.index) : -1;
  if (AllLines.waiting) {
    AllLines.waiting = false;
    if (!list.length) { showToast(tr('This field has no lines yet')); return; }
    allLinesOpen();
  }
  allLinesPop();
}
function allLinesToggle() {
  if (AllLines.on) { allLinesClose(); return; }
  if (!iHoldControl || AllLines.waiting) return;
  AllLines.waiting = true; // the host answers with the lines, or with a toast when AutoSteer is on
  AllLines.field = scene ? scene.fieldName : '';
  transport.send('lines.request');
  setTimeout(() => { AllLines.waiting = false; }, 3000); // refused: nothing comes
}
function allLinesOpen() {
  AllLines.on = true; AllLines.pick = -1;
  startMapTap({
    hint: tr('Tap a line to pick it'),
    onTap: (e, n) => allLinesTap(e, n),
    onCancel: allLinesClose,
  });
  const b = alEl('rn-alllines'); if (b) b.classList.add('on');
}
function allLinesClose() {
  if (!AllLines.on && !AllLines.waiting) return;
  AllLines.on = false; AllLines.waiting = false; AllLines.pick = -1;
  if (mapTap && mapTap.onCancel === allLinesClose) endMapTap();
  const b = alEl('rn-alllines'); if (b) b.classList.remove('on');
  allLinesPop();
}
// The nearest line to a tap, within a finger's width on the screen.
function allLinesTap(e, n) {
  const s = w2s(e, n);
  if (!s) return;
  let best = -1, bestD = ALL_LINES_TAP_PX;
  AllLines.lines.forEach((l, i) => {
    const d = allLinesScreenDist(l.draw, s[0], s[1]);
    if (d < bestD) { bestD = d; best = i; }
  });
  AllLines.pick = best; // a tap on nothing clears it
  allLinesPop();
}
function allLinesScreenDist(pts, px, py) {
  let best = Infinity, prev = null;
  for (const p of pts) {
    const q = pw(p.e, p.n) < 1 ? null : w2s(p.e, p.n); // not behind the camera
    if (prev && q) {
      const dx = q[0] - prev[0], dy = q[1] - prev[1], l2 = dx * dx + dy * dy;
      const u = l2 ? Math.max(0, Math.min(1, ((px - prev[0]) * dx + (py - prev[1]) * dy) / l2)) : 0;
      const d = Math.hypot(px - prev[0] - u * dx, py - prev[1] - u * dy);
      if (d < best) best = d;
    }
    prev = q;
  }
  return best;
}
// The box under the hint: the name, and Use (or Unhide and use for a hidden line) and Cancel.
function allLinesPop() {
  const pop = alEl('alllines-pop');
  const l = AllLines.on && AllLines.pick >= 0 ? AllLines.lines[AllLines.pick] : null;
  pop.classList.toggle('show', !!l);
  if (!l) return;
  alEl('al-name').textContent = l.name;
  alEl('al-hidden').style.display = l.visible ? 'none' : '';
  alEl('al-use').textContent = l.visible ? tr('Use line') : tr('Unhide and use');
}
alEl('alllines-pop').addEventListener('pointerdown', e => e.stopPropagation()); // not a map tap or a pan
alEl('al-use').addEventListener('pointerdown', e => {
  e.preventDefault();
  const l = AllLines.pick >= 0 ? AllLines.lines[AllLines.pick] : null;
  if (!l || !iHoldControl) return;
  transport.send('track.pickAny|' + l.index + (l.visible ? '' : ',1'));
  allLinesClose();
});
// Delete asks first (the Tracks list's own confirmation); the view stays open and shows the field's lines again.
alEl('al-delete').addEventListener('pointerdown', e => {
  e.preventDefault();
  const l = AllLines.pick >= 0 ? AllLines.lines[AllLines.pick] : null;
  if (!l || !iHoldControl) return;
  showConfirm(tr('Delete Line'), tr("Delete '{name}'? This cannot be undone.", { name: l.name }), () => {
    transport.send('track.delete|' + l.index);
    AllLines.pick = -1; allLinesPop();
    setTimeout(() => { if (AllLines.on) transport.send('lines.request'); }, 300);
  }, null, tr('Delete'), null, true);
});
alEl('al-cancel').addEventListener('pointerdown', e => { e.preventDefault(); AllLines.pick = -1; allLinesPop(); });
alEl('rn-alllines').addEventListener('pointerdown', e => { e.preventDefault(); allLinesToggle(); });
addEventListener('keydown', e => { if (e.key === 'Escape' && AllLines.on) allLinesClose(); });

// Each frame: the view ends when the field changes, AutoSteer goes on, or the screen loses control.
function allLinesWatch(op) {
  if (!AllLines.on) return;
  if (!iHoldControl || (op && op.autoSteer) || (scene && scene.fieldName !== AllLines.field)) allLinesClose();
}

// The lines, drawn under the vehicle: the ones in use or shown in one colour in one path, hidden ones grey and dashed
// in another, the picked one thick on top. Lines from the host are never edited, so a long one is drawn
// from its copy without the points that add nothing (drawnPts), and 20 curves cost three strokes, not 20.
function drawAllLinesSk(canvas) {
  if (!AllLines.on || !AllLines.lines.length) return;
  const shown = [], hidden = [];
  AllLines.lines.forEach((l, i) => {
    if (i === AllLines.pick) return;
    lineCmds(drawnPts(l.draw), false, l.visible ? shown : hidden);
  });
  strokeCmdsSk(canvas, hidden, SKP.allLinesHidden);
  strokeCmdsSk(canvas, shown, [SKP.allLinesShadow, SKP.allLines]);
  if (AllLines.pick >= 0) {
    const cmds = [];
    lineCmds(drawnPts(AllLines.lines[AllLines.pick].draw), false, cmds);
    strokeCmdsSk(canvas, cmds, [SKP.allLinesShadow, SKP.allLinesPick]);
  }
}
