import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage, claimTypeLabel, myr, statusLabel } from '../../core/format';
import { ExposureResponse, ManagerDashboard } from '../../core/models';
import { BarChartComponent, BarItem } from '../../shared/bar-chart.component';
import { DonutChartComponent, DonutItem } from '../../shared/donut-chart.component';
import { MetricCardComponent } from '../../shared/metric-card.component';

@Component({
  selector: 'app-manager-analytics',
  imports: [RouterLink, MatButtonModule, MatIconModule, MetricCardComponent, BarChartComponent, DonutChartComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal</div>
          <h1>Claims analytics</h1>
          <p>Portfolio mix, market concentration and liability exposure by segment.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/manager/exposure"><mat-icon>account_balance</mat-icon>Exposure detail</a>
          <a mat-flat-button color="primary" routerLink="/manager/exposure-history"><mat-icon>history</mat-icon>Exposure history</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading analytics…</span></div>
      } @else if (dashboard(); as d) {
        <div class="metric-grid metric-grid-6">
          @for (card of cards(); track card.label) {
            <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
          }
        </div>

        <div class="chart-grid">
          <section class="card chart-card">
            <div class="card-header"><div><h2>Claims by status</h2><p>Volume across the claim lifecycle.</p></div></div>
            <app-bar-chart [items]="statusBars()" />
          </section>
          <section class="card chart-card">
            <div class="card-header"><div><h2>Motor versus property</h2><p>Share of claims by insurance type.</p></div></div>
            <app-donut-chart [items]="typeDonut()" centerLabel="Claims" [centerValue]="d.totalClaims" />
          </section>
          <section class="card chart-card">
            <div class="card-header"><div><h2>Claims by market</h2><p>Claim count in each APAC market.</p></div></div>
            <app-bar-chart [items]="marketBars()" defaultTone="teal" />
          </section>
          <section class="card chart-card">
            <div class="card-header"><div><h2>Outstanding exposure by market</h2><p>Projected MYR exposure from the Exposure Worker.</p></div></div>
            <app-bar-chart [items]="exposureMarketBars()" defaultTone="red" />
          </section>
          <section class="card chart-card">
            <div class="card-header"><div><h2>Exposure by claim type</h2><p>Motor versus property outstanding liability.</p></div></div>
            <app-donut-chart [items]="exposureTypeDonut()" centerLabel="Outstanding MYR" [centerValue]="myr(exposure()?.summary?.outstandingExposureMyr ?? 0, 0)" />
          </section>
          <section class="card chart-card">
            <div class="card-header"><div><h2>Exposure by status</h2><p>Outstanding liability by lifecycle stage.</p></div></div>
            <app-bar-chart [items]="exposureStatusBars()" defaultTone="amber" />
          </section>
        </div>

        <section class="card">
          <div class="card-header"><div><h2>Market scorecard</h2><p>Claims volume and financial position by market, in MYR.</p></div></div>
          <div class="table-wrap">
            <table class="data-table">
              <thead><tr><th>Market</th><th class="text-right">Claims</th><th class="text-right">Claimed</th><th class="text-right">Reserve (claims)</th><th class="text-right">Paid (claims)</th><th class="text-right">Projected exposure</th><th class="text-right">Share of exposure</th></tr></thead>
              <tbody>
                @for (row of d.claimsByMarket; track row.market) {
                  <tr>
                    <td><span class="market-badge">{{ row.market }}</span> {{ marketName(row.market) }}</td>
                    <td class="text-right">{{ row.count }}</td>
                    <td class="text-right">{{ myr(row.claimedMyr) }}</td>
                    <td class="text-right">{{ myr(row.reserveMyr) }}</td>
                    <td class="text-right">{{ myr(row.paidMyr) }}</td>
                    <td class="text-right"><strong>{{ myr(exposureForMarket(row.market)) }}</strong></td>
                    <td class="text-right">{{ exposureShare(row.market).toFixed(1) }}%</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>
      }
    </div>
  `,
})
export class ManagerAnalyticsComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly dashboard = signal<ManagerDashboard | null>(null);
  readonly exposure = signal<ExposureResponse | null>(null);

  readonly cards = computed(() => {
    const d = this.dashboard();
    if (!d) return [];
    const e = this.exposure();
    const reserve = e?.summary.estimatedReserveMyr ?? 0;
    const paid = e?.summary.totalPaidMyr ?? 0;
    const paidRatio = reserve > 0 ? (paid / reserve) * 100 : 0;
    return [
      { label: 'Total claims', value: d.totalClaims, hint: `${d.outstandingClaims} open · ${d.settledClaims} settled`, icon: 'receipt_long', tone: 'navy' },
      { label: 'High-value active claims', value: d.highValueClaims, hint: 'Claimed ≥ MYR 25,000', icon: 'priority_high', tone: 'orange' },
      { label: 'Outstanding exposure', value: myr(e?.summary.outstandingExposureMyr ?? 0), hint: 'Asynchronous projection', icon: 'account_balance', tone: 'red' },
      { label: 'Paid-to-reserve ratio', value: `${paidRatio.toFixed(1)}%`, hint: `${myr(paid)} paid of ${myr(reserve)} reserve`, icon: 'payments', tone: 'teal' },
      { label: 'Avg. processing time', value: `${d.averageProcessingDays.toFixed(1)} days`, hint: `${d.decidedClaims} decided claims`, icon: 'timer', tone: 'purple' },
      { label: 'Overdue claims', value: d.overdueClaims, hint: 'Open more than 7 days', icon: 'schedule', tone: d.overdueClaims > 0 ? 'red' : 'slate' },
    ];
  });

  readonly statusBars = computed<BarItem[]>(() => {
    const d = this.dashboard();
    return d ? d.claimsByStatus.map((item) => ({ label: statusLabel(item.status), value: item.count, display: String(item.count) })) : [];
  });

  readonly typeDonut = computed<DonutItem[]>(() => {
    const d = this.dashboard();
    return d ? d.claimsByType.map((item, index) => ({ label: claimTypeLabel(item.claimType), value: item.count, color: index === 0 ? '#1d5fd6' : '#0f8a5f' })) : [];
  });

  readonly marketBars = computed<BarItem[]>(() => {
    const d = this.dashboard();
    return d ? d.claimsByMarket.map((item) => ({ label: item.market, value: item.count, display: `${item.count}` })) : [];
  });

  readonly exposureMarketBars = computed<BarItem[]>(() => {
    const e = this.exposure();
    return e ? e.byMarket.map((item) => ({ label: item.market, value: item.outstandingExposureMyr, display: myr(item.outstandingExposureMyr) })) : [];
  });

  readonly exposureTypeDonut = computed<DonutItem[]>(() => {
    const e = this.exposure();
    return e
      ? e.byClaimType.map((item, index) => ({ label: claimTypeLabel(item.claimType), value: item.outstandingExposureMyr, color: index === 0 ? '#1d5fd6' : '#0f8a5f' }))
      : [];
  });

  readonly exposureStatusBars = computed<BarItem[]>(() => {
    const e = this.exposure();
    return e ? e.byStatus.map((item) => ({ label: statusLabel(item.status), value: item.outstandingExposureMyr, display: myr(item.outstandingExposureMyr) })) : [];
  });

  readonly myr = myr;
  readonly marketName = (code: string) => ({ MY: 'Malaysia', SG: 'Singapore', ID: 'Indonesia', TH: 'Thailand', PH: 'Philippines', VN: 'Vietnam' } as Record<string, string>)[code] ?? code;

  ngOnInit(): void {
    void this.load();
  }

  exposureForMarket(market: string): number {
    return this.exposure()?.byMarket.find((item) => item.market === market)?.outstandingExposureMyr ?? 0;
  }

  exposureShare(market: string): number {
    const total = this.exposure()?.summary.outstandingExposureMyr ?? 0;
    return total > 0 ? (this.exposureForMarket(market) / total) * 100 : 0;
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const [dashboard, exposure] = await Promise.all([
        firstValueFrom(this.api.getManagerDashboard()),
        firstValueFrom(this.api.getManagerExposure()),
      ]);
      this.dashboard.set(dashboard);
      this.exposure.set(exposure);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
