import { Component, computed, input } from '@angular/core';
import { compactMoney, compactNumber } from '../core/format';

export interface TrendPoint {
  label: string;
  value: number;
  secondary?: number;
}

const LEFT = 58;
const RIGHT = 630;
const TOP = 18;
const BOTTOM = 202;

function niceMax(value: number): number {
  if (value <= 0) return 1;
  const exponent = Math.floor(Math.log10(value));
  const fraction = value / 10 ** exponent;
  const niceFraction = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
  return niceFraction * 10 ** exponent;
}

@Component({
  selector: 'app-trend-chart',
  template: `
    <div class="trend-chart">
      @if (points().length === 0) {
        <div class="chart-empty">No exposure history yet. Events will appear once the worker projects them.</div>
      } @else {
        <div class="chart-legend">
          <span><i class="dot primary"></i>{{ primaryLabel() }}</span>
          @if (hasSecondary()) {
            <span><i class="dot secondary"></i>{{ secondaryLabel() }}</span>
          }
        </div>
        <svg viewBox="0 0 660 238" class="trend-svg" preserveAspectRatio="xMidYMid meet" role="img" [attr.aria-label]="primaryLabel() + ' trend'">
          @for (tick of yTicks(); track tick.y) {
            <line x1="58" [attr.x2]="630" [attr.y1]="tick.y" [attr.y2]="tick.y" class="grid-line" />
            <text x="50" [attr.y]="tick.y + 4" text-anchor="end" class="axis-label">{{ tick.label }}</text>
          }
          @if (areaPath()) {
            <path [attr.d]="areaPath()" class="trend-area" />
          }
          <polyline [attr.points]="primaryPoints()" class="trend-line primary" />
          @if (hasSecondary()) {
            <polyline [attr.points]="secondaryPoints()" class="trend-line secondary" />
          }
          @for (dot of primaryDots(); track dot.x) {
            <circle [attr.cx]="dot.x" [attr.cy]="dot.y" r="3.5" class="trend-dot primary">
              <title>{{ dot.label }}: {{ dot.display }}</title>
            </circle>
          }
          @if (hasSecondary()) {
            @for (dot of secondaryDots(); track dot.x) {
              <circle [attr.cx]="dot.x" [attr.cy]="dot.y" r="3" class="trend-dot secondary">
                <title>{{ dot.label }}: {{ dot.display }}</title>
              </circle>
            }
          }
          @for (tick of xTicks(); track tick.x) {
            <text [attr.x]="tick.x" y="230" text-anchor="middle" class="axis-label">{{ tick.label }}</text>
          }
        </svg>
      }
    </div>
  `,
})
export class TrendChartComponent {
  readonly points = input<TrendPoint[]>([]);
  readonly primaryLabel = input('Outstanding exposure');
  readonly secondaryLabel = input('Total paid');

  readonly hasSecondary = computed(() => this.points().some((point) => point.secondary !== undefined));
  readonly maxValue = computed(() => niceMax(Math.max(...this.points().map((point) => Math.max(point.value, point.secondary ?? 0)), 1)));

  readonly geometry = computed(() => {
    const points = this.points();
    const max = this.maxValue();
    const count = points.length;
    return points.map((point, index) => {
      const x = count === 1 ? (LEFT + RIGHT) / 2 : LEFT + ((RIGHT - LEFT) * index) / (count - 1);
      const y = BOTTOM - (point.value / max) * (BOTTOM - TOP);
      const secondaryY = point.secondary !== undefined ? BOTTOM - (point.secondary / max) * (BOTTOM - TOP) : null;
      return { ...point, x, y, secondaryY };
    });
  });

  readonly primaryPoints = computed(() => this.geometry().map((p) => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(' '));
  readonly secondaryPoints = computed(() => this.geometry().map((p) => `${p.x.toFixed(1)},${(p.secondaryY ?? BOTTOM).toFixed(1)}`).join(' '));

  readonly areaPath = computed(() => {
    const data = this.geometry();
    if (data.length === 0) return '';
    const first = data[0];
    const last = data[data.length - 1];
    return `M ${first.x.toFixed(1)} ${BOTTOM} ` + data.map((p) => `L ${p.x.toFixed(1)} ${p.y.toFixed(1)}`).join(' ') + ` L ${last.x.toFixed(1)} ${BOTTOM} Z`;
  });

  readonly primaryDots = computed(() => this.geometry().map((p) => ({ x: p.x, y: p.y, label: p.label, display: compactMoney(p.value) })));
  readonly secondaryDots = computed(() =>
    this.geometry()
      .filter((p) => p.secondaryY !== null)
      .map((p) => ({ x: p.x, y: p.secondaryY as number, label: p.label, display: compactMoney(p.secondary ?? 0) }))
  );

  readonly yTicks = computed(() => {
    const max = this.maxValue();
    return [0, 0.25, 0.5, 0.75, 1].map((fraction) => ({
      y: BOTTOM - fraction * (BOTTOM - TOP),
      label: compactNumber(max * fraction),
    }));
  });

  readonly xTicks = computed(() => {
    const data = this.geometry();
    if (data.length <= 6) return data.map((p) => ({ x: p.x, label: p.label }));
    const step = Math.ceil(data.length / 6);
    return data
      .filter((_, index) => index % step === 0 || index === data.length - 1)
      .map((p) => ({ x: p.x, label: p.label }));
  });
}
