import { Component, computed, input } from '@angular/core';

export interface BarItem {
  label: string;
  value: number;
  display?: string;
  tone?: string;
}

@Component({
  selector: 'app-bar-chart',
  template: `
    <div class="bar-chart">
      @if (items().length === 0) {
        <div class="chart-empty">No data for this view yet.</div>
      }
      @for (item of items(); track item.label) {
        <div class="bar-row">
          <div class="bar-label" [title]="item.label">{{ item.label }}</div>
          <div class="bar-track">
            <div [class]="'bar-fill tone-' + (item.tone || defaultTone())" [style.width.%]="barWidth(item.value)"></div>
          </div>
          <div class="bar-value">{{ item.display ?? item.value }}</div>
        </div>
      }
    </div>
  `,
})
export class BarChartComponent {
  readonly items = input<BarItem[]>([]);
  readonly defaultTone = input('blue');

  readonly maxValue = computed(() => Math.max(...this.items().map((item) => item.value), 1));

  barWidth(value: number): number {
    if (value <= 0) return 0;
    return Math.max(2, Math.min(100, (value / this.maxValue()) * 100));
  }
}
