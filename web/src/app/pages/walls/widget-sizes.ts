import { mark } from '../../core/translation';
import type { WidgetSize } from '../../core/walls';

/** Les tailles d'un widget, sur l'accueil comme sur un écran mural : des clés, à traduire. */
export const sizeNames: Record<WidgetSize, string> = { 1: mark('Petit'), 2: mark('Large'), 4: mark('Toute la largeur') };
