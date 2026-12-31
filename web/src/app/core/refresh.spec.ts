import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { reloader } from './refresh';

describe('relecture', () => {
  it('demandée pendant une lecture, elle est faite quand celle-ci se termine', () => {
    const isLoading = signal(true);
    let reloads = 0;
    // Comme une vraie ressource : elle refuse de relire tant qu'une lecture est en route.
    const resource = { isLoading, reload: () => !isLoading() && ++reloads > 0 };
    const reload = TestBed.runInInjectionContext(() => reloader(resource));

    reload();
    reload();
    TestBed.tick();
    expect(reloads).toBe(0);

    isLoading.set(false);
    TestBed.tick();
    expect(reloads).toBe(1);

    reload();
    expect(reloads).toBe(2);
  });
});
