import { httpResource } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject } from '@angular/core';
import * as L from 'leaflet';
import 'leaflet.markercluster';
import { latest } from './latest';
import { DeviceKind, Position } from './models';
import { Session } from './session';
import { t } from './translation';

/** Le fond de carte, choisi par le serveur. */
export interface MapTiles {
  tileUrl: string;
  attribution: string;
}

interface MapSettings extends MapTiles {
  /** Vrai si le serveur sait chercher une adresse. */
  canSearch: boolean;
}

/**
 * L'adresse du fond de carte, marquée pour que le programme de fond de l'application la laisse passer : le navigateur
 * la demande alors lui-même, comme une image ordinaire, avec les consignes de sécurité de la page du moment. Passée
 * par le programme de fond, elle dépendrait de celles qu'il a reçues le jour de son installation.
 */
export const pastWorker = (tileUrl: string): string => `${tileUrl}${tileUrl.includes('?') ? '&' : '?'}ngsw-bypass`;

export const toLatLng = (position: Position): L.LatLngTuple => [position.latitude, position.longitude];

/** Le fond de carte, choisi par le serveur. */
@Injectable({ providedIn: 'root' })
export class MapBase {
  private readonly session = inject(Session);
  private readonly resource = httpResource<MapSettings>(() => (this.session.profile() ? { url: '/api/map' } : undefined));
  /** Null tant que rien n'est arrivé. */
  readonly settings = latest(this.resource);
  readonly failed = computed(() => !!this.resource.error());

  reload(): void {
    this.resource.reload();
  }

  options(view: Partial<L.MapOptions> = {}): L.MapOptions {
    return mapOptions(this.settings()!, view);
  }

  prepare(map: L.Map, destroyed: DestroyRef): void {
    prepareMap(map, destroyed);
  }
}

/** De nouvelles options à chaque carte : Leaflet ne partage pas un fond entre deux cartes. */
export function mapOptions({ tileUrl, attribution }: MapTiles, view: Partial<L.MapOptions> = {}): L.MapOptions {
  return {
    center: [25, 5], zoom: 2, minZoom: 2, maxZoom: 19, worldCopyJump: true, zoomControl: false,
    layers: [L.tileLayer(pastWorker(tileUrl), { attribution, maxZoom: 19 })],
    ...view,
  };
}

/** Les boutons en français, le plein écran, et une carte qui suit la taille de son cadre (menu réduit, fenêtre qui s'ouvre). */
export function prepareMap(map: L.Map, destroyed: DestroyRef): void {
  L.control.zoom({ zoomInTitle: t('Zoomer'), zoomOutTitle: t('Dézoomer') }).addTo(map);
  fullScreen(map, destroyed);
  map.attributionControl.setPrefix('<a href="https://leafletjs.com">Leaflet</a>');
  const observer = new ResizeObserver(() => map.invalidateSize());
  observer.observe(map.getContainer());
  // L'événement « unload » de Leaflet n'arrive pas : ngx-leaflet retire les écoutes avant de supprimer la carte.
  destroyed.onDestroy(() => {
    observer.disconnect();
    // Leaflet 1.9 termine sinon un zoom en cours sur une carte qui n'existe plus.
    (map as unknown as { _animatingZoom: boolean })._animatingZoom = false;
  });
}

/** Annoncé par la carte quand elle prend tout l'écran ou le rend. */
export const fullScreenChange = 'kiwibi:full';
export const isFullScreen = (map: L.Map): boolean => !!map.getContainer().closest('.kb-map-full');
/** Rend l'écran : une fenêtre ne se verrait pas par-dessus. */
export const leaveFullScreen = (map: L.Map): void => void map.fire('kiwibi:leave');

/** Safari a longtemps gardé ses propres noms. */
type OldSafari = { webkitRequestFullscreen?: () => void; webkitFullscreenElement?: Element; webkitExitFullscreen?: () => void };

/**
 * Le bouton « Plein écran », le même sur toutes les cartes. Le navigateur donne tout l'écran ; à défaut (Safari sur iPhone
 * ne le permet que pour une vidéo), la carte couvre toute la page.
 */
function fullScreen(map: L.Map, destroyed: DestroyRef): void {
  // Avec sa liste d'appareils, si elle en a une.
  const box = (map.getContainer().closest('.kb-map-frame') ?? map.getContainer()) as HTMLElement & OldSafari;
  const page = document as Document & OldSafari;
  const given = () => (page.fullscreenElement ?? page.webkitFullscreenElement) === box;
  const button = L.DomUtil.create('a') as HTMLAnchorElement;
  button.href = '#';
  button.setAttribute('role', 'button');

  const show = (full: boolean) => {
    box.classList.toggle('kb-map-full', full);
    document.documentElement.classList.toggle('kb-map-over', full);
    button.title = full ? t('Quitter le plein écran') : t('Plein écran');
    button.setAttribute('aria-label', button.title);
    button.innerHTML = `<i class="bi ${full ? 'bi-fullscreen-exit' : 'bi-arrows-fullscreen'}" aria-hidden="true"></i>`;
    map.fire(fullScreenChange);
  };
  const enter = async () => {
    try {
      if (box.requestFullscreen) await box.requestFullscreen();
      else box.webkitRequestFullscreen?.();
    } catch {
      // Refusé : la carte couvre la page.
    }
    show(true);
  };
  const leave = () => {
    if (given()) void (page.exitFullscreen ? page.exitFullscreen() : page.webkitExitFullscreen?.());
    show(false);
  };
  // « Échap » rend l'écran sans passer par le bouton.
  const changed = () => { if (!given() && isFullScreen(map)) show(false); };
  const escape = (e: KeyboardEvent) => {
    if (e.key !== 'Escape' || !isFullScreen(map)) return;
    // La fenêtre qui contient la carte, elle, reste ouverte.
    e.stopImmediatePropagation();
    leave();
  };

  const control = new L.Control({ position: 'topright' });
  control.onAdd = () => {
    const bar = L.DomUtil.create('div', 'leaflet-bar');
    bar.append(button);
    L.DomEvent.disableClickPropagation(bar);
    L.DomEvent.on(button, 'click', (e) => {
      L.DomEvent.preventDefault(e);
      if (isFullScreen(map)) leave();
      else void enter();
    });
    return bar;
  };
  show(false);
  control.addTo(map);
  map.on('kiwibi:leave', () => { if (isFullScreen(map)) leave(); });
  document.addEventListener('fullscreenchange', changed);
  document.addEventListener('webkitfullscreenchange', changed);
  document.addEventListener('keydown', escape, true);
  destroyed.onDestroy(() => {
    document.removeEventListener('fullscreenchange', changed);
    document.removeEventListener('webkitfullscreenchange', changed);
    document.removeEventListener('keydown', escape, true);
    if (isFullScreen(map)) leave();
  });
}

interface PinOptions extends L.MarkerOptions {
  offline?: boolean;
}

/** Le point d'un appareil. « name » est lu au survol et par les lecteurs d'écran. */
export function pin(position: Position, kind: DeviceKind, name: string, offline = false, more: L.MarkerOptions = {}): L.Marker {
  const options: PinOptions = {
    title: name, offline, ...more,
    icon: L.divIcon({
      className: `kb-pin${offline ? ' off' : ''}`, iconSize: [36, 36],
      html: `<span class="kb-kind ${kind.color}"><i class="bi ${kind.icon}" aria-hidden="true"></i></span>`,
    }),
  };
  return L.marker(toLatLng(position), options);
}

/** Un groupe de points : leur nombre, et un repère si l'un d'eux est marqué (hors ligne, suspendu…). */
export function groupIcon(words: (count: number, marked: number) => string): (cluster: L.MarkerCluster) => L.DivIcon {
  return (cluster) => {
    const markers = cluster.getAllChildMarkers();
    const marked = markers.filter((m) => (m.options as PinOptions).offline).length;
    const text = words(markers.length, marked);
    return L.divIcon({
      className: `kb-cluster${marked ? ' off' : ''}`, iconSize: [44, 44],
      html: `<span title="${markers.length}${text}">${markers.length}<span class="visually-hidden">${text}</span></span>`,
    });
  };
}

export const clusterIcon = groupIcon((_, offline) =>
  ' ' + (offline ? t('appareils, dont {{offline}} hors ligne', { offline }) : t('appareils')));
