// Markup: draw on a picture of the current view, then save or print it.
export class Markup {
  constructor(container, picture, colour = '#e0201b') {
    this.colour = colour;
    this.tool = 'pen';
    this.items = [];
    this.layer = document.createElement('div');
    this.layer.className = 'markup';
    this.canvas = document.createElement('canvas');
    this.layer.appendChild(this.canvas);
    container.appendChild(this.layer);
    this.image = new Image();
    this.image.onload = () => this.draw();
    this.image.src = picture;
    this.listen();
  }

  listen() {
    let current = null;
    const at = e => { const r = this.canvas.getBoundingClientRect(); return [(e.clientX - r.left) * this.image.width / r.width, (e.clientY - r.top) * this.image.height / r.height]; };
    this.canvas.addEventListener('pointerdown', e => {
      if (e.button !== 0) return;
      if (this.tool === 'text') { this.askText(e, at(e)); return; }
      this.canvas.setPointerCapture(e.pointerId);
      current = { tool: this.tool, colour: this.colour, points: [at(e), at(e)] };
      this.items.push(current);
    });
    this.canvas.addEventListener('pointermove', e => {
      if (!current) return;
      if (current.tool === 'pen') current.points.push(at(e)); else current.points[1] = at(e);
      this.draw();
    });
    this.canvas.addEventListener('pointerup', () => { current = null; });
  }

  askText(event, point) {
    const box = document.createElement('input');
    box.className = 'markup-text';
    box.style.left = `${event.offsetX}px`;
    box.style.top = `${event.offsetY - 14}px`;
    box.style.color = this.colour;
    this.layer.appendChild(box);
    box.focus();
    const finish = keep => {
      if (keep && box.value.trim()) { this.items.push({ tool: 'text', colour: this.colour, points: [point], text: box.value.trim() }); this.draw(); }
      box.remove();
    };
    box.addEventListener('keydown', e => { if (e.key === 'Enter') finish(true); if (e.key === 'Escape') finish(false); e.stopPropagation(); });
    box.addEventListener('blur', () => finish(true));
  }

  undo() { this.items.pop(); this.draw(); }

  clear() { this.items = []; this.draw(); }

  draw() {
    const { width, height } = this.image;
    if (!width) return;
    if (this.canvas.width !== width) { this.canvas.width = width; this.canvas.height = height; }
    const g = this.canvas.getContext('2d');
    g.drawImage(this.image, 0, 0);
    const size = Math.max(2, Math.round(width / 500));
    g.lineWidth = size;
    g.lineCap = g.lineJoin = 'round';
    for (const item of this.items) {
      g.strokeStyle = g.fillStyle = item.colour;
      const [[x0, y0], [x1, y1] = []] = item.points;
      g.beginPath();
      if (item.tool === 'pen') {
        g.moveTo(x0, y0);
        for (const [x, y] of item.points) g.lineTo(x, y);
        g.stroke();
      } else if (item.tool === 'box') {
        g.strokeRect(Math.min(x0, x1), Math.min(y0, y1), Math.abs(x1 - x0), Math.abs(y1 - y0));
      } else if (item.tool === 'arrow') {
        const angle = Math.atan2(y1 - y0, x1 - x0), head = size * 6;
        g.moveTo(x0, y0); g.lineTo(x1, y1); g.stroke();
        g.beginPath(); g.moveTo(x1, y1);
        g.lineTo(x1 - head * Math.cos(angle - 0.45), y1 - head * Math.sin(angle - 0.45));
        g.lineTo(x1 - head * Math.cos(angle + 0.45), y1 - head * Math.sin(angle + 0.45));
        g.closePath(); g.fill();
      } else if (item.tool === 'text') {
        g.font = `${size * 9}px "Segoe UI", sans-serif`;
        g.textBaseline = 'middle';
        g.fillText(item.text, x0, y0);
      }
    }
  }

  picture() { this.draw(); return this.canvas.toDataURL('image/png'); }

  close() { this.layer.remove(); }
}
