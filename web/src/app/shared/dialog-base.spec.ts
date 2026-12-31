import { Injectable } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BsModalRef } from 'ngx-bootstrap/modal';
import { DialogBase } from './dialog-base';

@Injectable()
class Sample extends DialogBase {
  readonly action = vi.fn(async () => {});
  send = () => this.run(this.action);
}

describe('fenêtre', () => {
  const hide = vi.fn();
  let dialog: Sample;

  beforeEach(() => {
    hide.mockClear();
    TestBed.configureTestingModule({ providers: [Sample, { provide: BsModalRef, useValue: { hide } }] });
    dialog = TestBed.inject(Sample);
  });

  it('n’envoie qu’une fois, même si on appuie encore pendant qu’elle se ferme', async () => {
    await dialog.send();
    await dialog.send();
    expect(dialog.action).toHaveBeenCalledTimes(1);
    expect(hide).toHaveBeenCalledTimes(1);
  });

  it('permet de réessayer après un refus', async () => {
    dialog.action.mockRejectedValueOnce(new Error('refus'));
    await dialog.send();
    expect(dialog.error()).not.toBeNull();
    await dialog.send();
    expect(dialog.done).toBe(true);
  });
});
