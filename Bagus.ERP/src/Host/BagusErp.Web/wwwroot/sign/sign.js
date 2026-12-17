// Drawing the signature with a finger, pen or mouse. Without a drawing the form is not sent.
(() => {
  const pad = document.getElementById("pad"); if (!pad) return;
  const g = pad.getContext("2d"); g.lineWidth = 2.2; g.lineCap = "round"; g.strokeStyle = "#16203a";
  let drawing = false, drawn = false;
  const at = e => { const r = pad.getBoundingClientRect(); return [(e.clientX - r.left) * pad.width / r.width, (e.clientY - r.top) * pad.height / r.height]; };
  pad.addEventListener("pointerdown", e => { drawing = true; pad.setPointerCapture(e.pointerId); g.beginPath(); g.moveTo(...at(e)); });
  pad.addEventListener("pointermove", e => { if (!drawing) return; g.lineTo(...at(e)); g.stroke(); drawn = true; });
  pad.addEventListener("pointerup", () => drawing = false);
  document.getElementById("clear").onclick = () => { g.clearRect(0, 0, pad.width, pad.height); drawn = false; };
  document.getElementById("sign").addEventListener("submit", e => {
    if (e.submitter?.value === "decline") return;
    if (!drawn) { e.preventDefault(); pad.style.borderColor = "#b3261e"; return; }
    document.getElementById("image").value = pad.toDataURL("image/png");
  });
})();
