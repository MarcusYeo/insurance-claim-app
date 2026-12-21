import { Component, input } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';

@Component({
  selector: 'app-metric-card',
  imports: [MatIconModule],
  template: `
    <div class="metric-card" [class]="'metric-card tone-' + tone()">
      <div class="metric-top">
        <div class="metric-icon"><mat-icon>{{ icon() }}</mat-icon></div>
        <div class="metric-label">{{ label() }}</div>
      </div>
      <div class="metric-value">{{ value() }}</div>
      @if (hint()) {
        <div class="metric-hint">{{ hint() }}</div>
      }
    </div>
  `,
})
export class MetricCardComponent {
  readonly label = input.required<string>();
  readonly value = input.required<string | number>();
  readonly hint = input('');
  readonly icon = input('insights');
  readonly tone = input('navy');
}
