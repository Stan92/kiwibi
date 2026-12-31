import { Component, computed, inject, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog, Values, valueText } from '../../core/catalog';
import { fullIntensity, lightCodes, orderCode, readColor, split } from '../../core/elements';
import { SceneStep, SceneThing, orderOf, valueOf, withLight } from '../../core/scenes';
import { OrderFields } from '../devices/order-fields';

/** Les réglages d'une ligne d'une ambiance : ceux d'une ampoule ensemble, avec des curseurs, ou celui d'un appareil. */
@Component({
  selector: 'kiwibi-scene-fields',
  imports: [OrderFields, TranslatePipe],
  template: `
    @if (bulb(); as b) {
      <div class="form-check form-switch kb-setting">
        <label class="form-check-label" [for]="prefix() + '-on'">{{ 'Allumée' | translate }}</label>
        <input #toggle type="checkbox" role="switch" class="form-check-input" [id]="prefix() + '-on'" [checked]="b.on" (change)="turn(toggle.checked)" />
      </div>
      @if (b.on) {
        @for (row of b.sliders; track row.code) {
          <div class="kb-lamp-row" [class.idle]="row.idle">
            <label [for]="prefix() + '-' + row.code">{{ row.name }}</label>
            <input
              #level type="range" class="form-range" [class.kb-white]="row.code === codes.white" [id]="prefix() + '-' + row.code" [min]="row.min" [max]="row.max"
              [value]="row.value ?? row.middle" (input)="set(row.code, row.parameter, level.value)"
            />
            <span class="kb-lamp-value">{{ row.text }}</span>
          </div>
        }
        @if (b.color; as row) {
          <div class="kb-lamp-row" [class.idle]="!row.value">
            <label [for]="prefix() + '-color'">{{ row.name }}</label>
            <input #tint type="color" class="form-control form-control-color" [id]="prefix() + '-color'" [value]="'#' + (row.value ?? 'ff8800')" (change)="paint(row.parameter, tint.value)" />
          </div>
        }
      }
    } @else {
      @for (one of others(); track one.step.type) {
        <kiwibi-order-fields [prefix]="prefix() + '-' + $index" [order]="one.order" [values]="one.step.data" (valuesChange)="fill(one.step, $event)" />
      }
    }
  `,
  host: { class: 'kb-fields' },
})
export class SceneFields {
  readonly thing = input.required<SceneThing>();
  readonly steps = model.required<SceneStep[]>();
  readonly prefix = input.required<string>();

  private readonly catalog = inject(Catalog);
  protected readonly codes = lightCodes;
  private readonly words = computed(() => this.catalog.of(this.thing().deviceId));

  private order(code: string) {
    const kind = split(this.thing().steps[0].type)?.kind;
    const type = kind ? orderCode(kind, code) : '';
    return this.thing().orders.includes(type) ? orderOf(this.thing(), type, this.words()) : null;
  }

  private value(code: string): string | null {
    const step = this.steps().find((s) => split(s.type)?.code === code);
    return step ? valueOf(step) : null;
  }

  /** Null : ce n'est pas une ampoule. */
  protected readonly bulb = computed(() => {
    if (!this.thing().element || !this.order(lightCodes.on)) return null;
    const color = this.order(lightCodes.color);
    const sliders = [lightCodes.brightness, lightCodes.white].flatMap((code) => {
      const order = this.order(code);
      if (!order) return [];
      const [p, value] = [order.parameters[0], this.value(code)];
      const [min, max] = [p.min ?? 0, p.max ?? 100];
      return [{ code, name: order.name, parameter: p.code, min, max, middle: Math.round((min + max) / 2), value, idle: value === null, text: value === null ? '–' : valueText(p, value) }];
    });
    return {
      on: this.value(lightCodes.on) === 'on', sliders,
      color: color ? { name: color.name, parameter: color.parameters[0].code, value: this.value(lightCodes.color) } : null,
    };
  });

  protected readonly others = computed(() => this.steps().flatMap((step) => {
    const order = orderOf(this.thing(), step.type, this.words());
    return order ? [{ step, order }] : [];
  }));

  protected set(code: string, parameter: string, value: string): void {
    this.steps.set(withLight(this.steps(), this.thing(), code, value, parameter));
  }

  /** Rallumée, elle reprend ses réglages du moment ; sans eux, une lumière franche. */
  protected turn(on: boolean): void {
    const parameter = this.order(lightCodes.on)!.parameters[0].code;
    const now = this.thing().steps.filter((s) => split(s.type)?.code !== lightCodes.on);
    this.steps.set(withLight(on ? now : [], this.thing(), lightCodes.on, on ? 'on' : 'off', parameter));
    const level = on && !now.length && this.order(lightCodes.brightness)?.parameters[0];
    if (level) this.set(lightCodes.brightness, level.code, String(level.max ?? 100));
  }

  protected paint(parameter: string, value: string): void {
    const color = readColor(value);
    if (color) this.set(lightCodes.color, parameter, fullIntensity(color));
  }

  protected fill(step: SceneStep, data: Values): void {
    this.steps.update((all) => all.map((one) => (one.type === step.type ? { ...one, data } : one)));
  }
}
