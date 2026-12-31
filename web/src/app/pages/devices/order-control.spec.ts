import { provideHttpClient } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Order, OrderParameter, Values } from '../../core/catalog';
import { provideTestTranslation } from '../../core/translation';
import { OrderControl } from './order-control';

const parameter = (code: string, kind: OrderParameter['kind'], more: Partial<OrderParameter> = {}): OrderParameter => ({
  code, name: code, kind, required: true, min: null, max: null, choices: [], unit: null, ...more,
});
const volume: Order = { code: 'volume', name: 'Volume', warning: null, parameters: [parameter('value', 'number', { min: 0, max: 100, unit: '%' })] };
const page4: Order = {
  code: 'show_page', name: 'Page', warning: null,
  parameters: [parameter('value', 'choice', { choices: ['watch', 'weather', 'radio', 'game'].map((code) => ({ code, name: code })) })],
};
const message: Order = { code: 'notify', name: 'Message', warning: null, parameters: [parameter('title', 'text', { max: 60 }), parameter('text', 'text')] };

describe('commande', () => {
  let fixture: ComponentFixture<OrderControl>;
  let page: HTMLElement;
  let sent: Values[];
  let accepted: boolean;

  beforeEach(() => TestBed.configureTestingModule({ providers: [provideHttpClient(), provideTestTranslation()] }));

  const show = (order: Order, state: Values) => {
    sent = [];
    accepted = true;
    fixture = TestBed.createComponent(OrderControl);
    fixture.componentRef.setInput('order', order);
    fixture.componentRef.setInput('state', state);
    fixture.componentRef.setInput('send', async (_: Order, data: Values) => (sent.push(data), accepted));
    fixture.detectChanges();
    page = fixture.nativeElement;
  };
  const settle = async () => {
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  const type = (selector: string, value: string, event: string) => {
    const field = page.querySelector<HTMLInputElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event(event));
    fixture.detectChanges();
  };

  it('envoie un réglage dès qu’il change, et revient à celui de la carte s’il n’a pas abouti', async () => {
    show(volume, { volume: '40' });
    type('input', '70', 'change');
    await settle();
    expect(sent).toEqual([{ value: '70' }]);
    expect(page.textContent).toContain('70 %');
    fixture.componentRef.setInput('rejected', 'ordre-1');
    fixture.detectChanges();
    expect(page.textContent).toContain('40 %');

    accepted = false;
    type('input', '90', 'change');
    await settle();
    expect(page.textContent).toContain('40 %');
  });

  it('laisse une liste déroulante sur son choix après l’envoi, même refusé par la carte', async () => {
    show(page4, {});
    type('select', 'weather', 'change');
    page.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
    expect(sent).toEqual([{ value: 'weather' }]);
    expect(page.querySelector('select')!.value).toBe('weather');

    fixture.componentRef.setInput('rejected', 'ordre-1');
    fixture.detectChanges();
    expect(page.querySelector('select')!.value).toBe('weather');
  });

  it('propose les stations que la carte annonce, et n’enregistre leur liste qu’à la demande', async () => {
    const station: Order = { code: 'radio_station', name: 'Station', warning: null, parameters: [parameter('value', 'text', { choicesFrom: 'radio_stations' })] };
    const four = ['FIP', 'Nova', 'Jazz', 'Info'].map((name) => `${name}\thttp://radio.test/${name}`);
    const state = { radio_station: 'Nova', radio_stations: four.join('\n') };
    show(station, state);
    expect([...page.querySelectorAll('option')].map((o) => o.value)).toEqual(['FIP', 'Nova', 'Jazz', 'Info']);
    expect(page.querySelector('select')!.value).toBe('Nova');
    type('select', 'Jazz', 'change');
    await settle();
    expect(sent).toEqual([{ value: 'Jazz' }]);

    show({ code: 'radio_stations', name: 'Stations', warning: null, parameters: [parameter('value', 'stations', { required: false })] }, state);
    expect(page.querySelector('summary')!.textContent).toContain('4 stations');
    page.querySelector<HTMLButtonElement>('[aria-label="Retirer Nova"]')!.click();
    fixture.detectChanges();
    page.querySelector<HTMLButtonElement>('[aria-label="Monter Jazz"]')!.click();
    fixture.detectChanges();
    expect(sent).toEqual([]);
    page.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
    expect(sent).toEqual([{ value: [four[2], four[0], four[3]].join('\n') }]);
  });

  it('garde une saisie quand la carte annonce un autre changement', async () => {
    show(message, { volume: '40' });
    type('input', 'Le colis', 'input');
    fixture.componentRef.setInput('state', { volume: '50' });
    fixture.detectChanges();
    expect(page.querySelector('input')!.value).toBe('Le colis');

    page.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
    expect(sent).toEqual([{ title: 'Le colis' }]);
    expect(page.querySelector('input')!.value).toBe('');
  });
});
