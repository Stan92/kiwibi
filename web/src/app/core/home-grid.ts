/** Ce qu'il faut savoir d'un widget pour le placer. */
export interface Cell<T> {
  item: T;
  /** Colonnes et rangées voulues. */
  columns: number;
  rows: number;
  /** Il profite d'une place de plus (une image plus grande, plus de lignes) : il s'étire le premier. */
  elastic: boolean;
}

/** Sa place, en rangées et colonnes à partir de zéro. */
export interface Box<T> {
  item: T;
  row: number;
  column: number;
  width: number;
  height: number;
}

interface Placed<T> extends Box<T> {
  elastic: boolean;
}

/**
 * Place les widgets dans l'ordre, chacun à la première place où il tient, puis étire des voisins jusqu'à ce qu'il ne
 * reste aucun vide. Rend les places de haut en bas et de gauche à droite : l'ordre de lecture.
 */
export function arrange<T>(cells: Cell<T>[], columns: number): Box<T>[] {
  // Très rare : un vide entouré de quatre widgets en tourniquet. Avec des widgets d'une seule rangée, il n'y en a jamais.
  const boxes = fill(cells, columns) ?? fill(cells.map((c) => ({ ...c, rows: 1 })), columns)!;
  return boxes
    .sort((a, b) => a.row - b.row || a.column - b.column)
    .map(({ item, row, column, width, height }) => ({ item, row, column, width, height }));
}

/** Null s'il reste un vide que personne ne peut remplir. */
function fill<T>(cells: Cell<T>[], columns: number): Placed<T>[] | null {
  const grid: (Placed<T> | undefined)[][] = [];
  const put = (box: Placed<T>) => {
    for (let r = box.row; r < box.row + box.height; r++) for (let c = box.column; c < box.column + box.width; c++) (grid[r] ??= [])[c] = box;
  };
  const free = (row: number, column: number, height: number, width: number): boolean => {
    if (row < 0 || column < 0 || column + width > columns) return false;
    for (let r = row; r < row + height; r++) for (let c = column; c < column + width; c++) if (grid[r]?.[c]) return false;
    return true;
  };

  const boxes = cells.map(({ item, columns: wanted, rows: height, elastic }): Placed<T> => {
    const width = Math.min(wanted, columns);
    for (let row = 0; ; row++) for (let column = 0; column + width <= columns; column++) {
      if (!free(row, column, height, width)) continue;
      const box = { item, row, column, width, height, elastic };
      put(box);
      return box;
    }
  });
  const rows = Math.max(0, ...boxes.map((b) => b.row + b.height));

  /** Le premier vide, et le voisin qui s'y étire au moindre coût : vers le bas d'abord, un petit avant un grand. */
  const stretch = (row: number, column: number): boolean => {
    let best: { box: Placed<T>; cost: number; next: Partial<Placed<T>> } | null = null;
    const offer = (box: Placed<T>, direction: number, next: Partial<Placed<T>>) => {
      const cost = direction + (box.elastic ? 0 : 3) + (box.height * box.width) / 10;
      if (!best || cost < best.cost) best = { box, cost, next };
    };
    for (const box of boxes) {
      const over = column >= box.column && column < box.column + box.width;
      const beside = row >= box.row && row < box.row + box.height;
      if (over && box.row + box.height === row && free(row, box.column, 1, box.width)) offer(box, 0, { height: box.height + 1 });
      if (over && box.row === row + 1 && free(row, box.column, 1, box.width)) offer(box, 0.5, { row, height: box.height + 1 });
      if (beside && box.column + box.width === column && free(box.row, column, box.height, 1)) offer(box, 1, { width: box.width + 1 });
      if (beside && box.column === column + 1 && free(box.row, column, box.height, 1)) offer(box, 1.5, { column, width: box.width + 1 });
    }
    if (!best) return false;
    const { box, next } = best as { box: Placed<T>; next: Partial<Placed<T>> };
    put(Object.assign(box, next));
    return true;
  };
  for (let row = 0; row < rows; row++) for (let column = 0; column < columns; column++) {
    while (!grid[row]?.[column]) if (!stretch(row, column)) return null;
  }
  return boxes;
}
