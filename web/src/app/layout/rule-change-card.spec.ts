import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RuleDraft } from '../core/alerts';
import { Assistant, RuleChangeProposal } from '../core/assistant';
import { Catalog, Vocabulary } from '../core/catalog';
import { Session } from '../core/session';
import { provideTestTranslation } from '../core/translation';
import { RuleChangeCard } from './rule-change-card';

const rule: RuleDraft = {
  name: 'Panne', placeId: null, deviceId: 'd', kind: 'offline', signal: null, comparison: null, threshold: null, minutes: 10,
};

describe('RuleChangeCard', () => {
  const show = (change: Partial<RuleChangeProposal['change']>, canManage = true) => {
    TestBed.configureTestingModule({
      providers: [
        provideTestTranslation(),
        provideRouter([]), { provide: Assistant, useValue: {} }, { provide: Session, useValue: { canManage: () => canManage } },
        { provide: Catalog, useValue: { of: () => new Vocabulary([], []), all: () => new Vocabulary([], []) } },
      ],
    });
    const fixture = TestBed.createComponent(RuleChangeCard);
    fixture.componentRef.setInput('proposal', {
      id: 'p', state: 'pending', rule: null, command: null, target: 'Sonde', devices: [], same: null,
      change: { gesture: 'edit', before: rule, after: rule, enabled: true, open: 0, alerts: 0, outdated: false, ...change },
    });
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    return { text: element.textContent!.replace(/\s+/g, ' '), buttons: element.querySelectorAll('button').length };
  };

  it('prévient de ce qu’une suppression emporte', () => {
    expect(show({ gesture: 'delete', open: 1, alerts: 4 }).text).toContain('Ses 4 alertes, en cours et passées, seront effacées aussi.');
  });

  it('montre un nouveau nom, et qu’une règle suspendue le reste', () => {
    const { text } = show({ after: { ...rule, name: 'Coupure' }, enabled: false });
    expect(text).toContain('Nouveau nom : Coupure');
    expect(text).not.toContain('Avant');
    expect(text).toContain('Elle est suspendue, et le restera.');
  });

  it('ne s’accepte plus si la règle a changé, ni par un simple utilisateur', () => {
    expect(show({ outdated: true }).buttons).toBe(0);
    TestBed.resetTestingModule();
    expect(show({}, false).buttons).toBe(0);
  });
});
