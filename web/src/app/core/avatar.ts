import { PageError } from './errors';
import { t } from './translation';

const size = 256;

/** Le plus grand carré au centre d'une image. */
export function centerSquare(width: number, height: number): { x: number; y: number; side: number } {
  const side = Math.min(width, height);
  return { x: (width - side) / 2, y: (height - side) / 2, side };
}

/**
 * L'image choisie, recadrée en carré, réduite et réécrite en JPEG. Elle perd ainsi ce que le téléphone y avait noté,
 * comme l'endroit où elle a été prise.
 */
export async function toAvatar(file: Blob): Promise<Blob> {
  const image = await createImageBitmap(file).catch(() => null);
  const canvas = document.createElement('canvas');
  const pen = canvas.getContext('2d');
  if (!image || !pen) throw new PageError(t('Cette image ne peut pas être lue. Essayez un fichier JPEG ou PNG.'));
  canvas.width = canvas.height = size;
  pen.fillStyle = 'white'; // le JPEG n'a pas de transparence
  pen.fillRect(0, 0, size, size);
  pen.imageSmoothingQuality = 'high';
  const { x, y, side } = centerSquare(image.width, image.height);
  pen.drawImage(image, x, y, side, side, 0, 0, size, size);
  image.close();
  return new Promise((resolve, reject) =>
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new PageError(t('L\'image n\'a pas pu être préparée.')))), 'image/jpeg', 0.85),
  );
}
