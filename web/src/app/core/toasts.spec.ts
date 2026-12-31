import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Toasts } from './toasts';

describe('messages brefs', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('disparaissent seuls, un échec plus tard qu’un succès', () => {
    const toasts = TestBed.inject(Toasts);
    toasts.success('Radio : fait');
    toasts.failure('Volume : la carte n’a pas répondu');
    expect(toasts.items().map((t) => t.failed)).toEqual([false, true]);

    vi.advanceTimersByTime(Toasts.successMs);
    expect(toasts.items().map((t) => t.text)).toEqual(['Volume : la carte n’a pas répondu']);
    vi.advanceTimersByTime(Toasts.failureMs);
    expect(toasts.items()).toEqual([]);
  });

  it('ne s’empilent pas au-delà de trois, et se ferment à la main', () => {
    const toasts = TestBed.inject(Toasts);
    ['un', 'deux', 'trois', 'quatre'].forEach((text) => toasts.success(text));
    expect(toasts.items().map((t) => t.text)).toEqual(['deux', 'trois', 'quatre']);
    toasts.dismiss(toasts.items()[0].id);
    expect(toasts.items().map((t) => t.text)).toEqual(['trois', 'quatre']);
  });

  it('proposent un geste qui ne sert qu’une fois et restent le temps de le faire', () => {
    const toasts = TestBed.inject(Toasts);
    const run = vi.fn();
    toasts.offer('« Lampe » est à la corbeille.', { label: 'Annuler', run });
    vi.advanceTimersByTime(Toasts.successMs);
    expect(toasts.items()).toHaveLength(1);
    toasts.run(toasts.items()[0]);
    expect(run).toHaveBeenCalledOnce();
    expect(toasts.items()).toEqual([]);
  });
});
