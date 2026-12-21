import { Component, computed, input } from '@angular/core';

export interface DonutItem {
  label: string;
  value: number;
  color?: string;
}

const PALETTE = ['#1d5fd6', '#0f8a5f', '#f2a900', '#7a5af8', '#c8102e', '#0ea5b7', '#e86a33', '#64748b'];

@Component({
  selector: 'app-donut-chart',
  template: `
    <div class="donut-wrap">
      <div class="donut-svg-wrap">
        <svg viewBox="0 0 140 140" class="donut" role="img" aria-label="Donut chart">
          <circle cx="70" cy="70" r="54" fill="none" stroke="var(--border)" stroke-width="18" />
          @for (seg of segments(); track seg.label) {
            <circle
              cx="70"
              cy="70"
              r="54"
              fill="none"
              [attr.stroke]="seg.color"
              stroke-width="18"
              [attr.stroke-dasharray]="seg.dash"
              [attr.stroke-dashoffset]="seg.offset"
              transform="rotate(-90 70 70)"
            >
              <title>{{ seg.label }}: {{ seg.value }}</title>
            </circle>
          }
        </svg>
        <div class="donut-center">
          <div class="donut-total">{{ centerValue() ?? total() }}</div>
          <div class="donut-caption">{{ centerLabel() }}</div>
        </div>
      </div>
      <div class="donut-legend">
        @for (seg of segments(); track seg.label) {
          <div class="legend-item">
            <span class="legend-dot" [style.background]="seg.color"></span>
            <span class="legend-label">{{ seg.label }}</span>
            <span class="legend-value">{{ seg.value }}</span>
          </div>
        }
        @if (segments().length === 0) {
          <div class="chart-empty">No data for this view yet.</div>
        }
      </div>
    </div>
  `,
})
export class DonutChartComponent {
  readonly items = input<DonutItem[]>([]);
  readonly centerLabel = input('Total');
  readonly centerValue = input<string | number | null>(null);

  readonly total = computed(() => this.items().reduce((sum, item) => sum + item.value, 0));

  readonly segments = computed(() => {
    const total = this.total();
    const circumference = 2 * Math.PI * 54;
    let cumulative = 0;
    return this.items()
      .filter((item) => item.value > 0)
      .map((item, index) => {
        const fraction = total > 0 ? item.value / total : 0;
        const length = fraction * circumference;
        const visible = Math.max(0, length - 2);
        const segment = {
          label: item.label,
          value: item.value,
          color: item.color ?? PALETTE[index % PALETTE.length],
          dash: `${visible} ${circumference - visible}`,
          offset: -cumulative,
        };
        cumulative += length;
        return segment;
      });
  });
}
