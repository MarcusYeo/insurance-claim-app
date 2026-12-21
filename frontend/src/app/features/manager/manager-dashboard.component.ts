import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  formatDateTime,
  money,
  myr,
  priorityTone,
  statusLabel,
  statusTone,
  timeAgo,
  titleCase,
} from '../../core/format';
import {
  ExposureHistoryResponse,
  ExposureResponse,
  ManagerDashboard,
  ManagerPerformance,
  ManagerWorkload,
} from '../../core/models';
import { BarChartComponent, BarItem } from '../../shared/bar-chart.component';
import { DonutChartComponent, DonutItem } from '../../shared/donut-chart.component';
import { MetricCardComponent } from '../../shared/metric-card.component';
import { TrendChartComponent, TrendPoint } from '../../shared/trend-chart.component';

@Component({
  selector: 'app-manager-dashboard',
  imports: [
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MetricCardComponent,
    BarChartComponent,
    DonutChartComponent,
    TrendChartComponent,
  ],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal</div>
          <h1>Management dashboard</h1>
          <p>Operational oversight, team performance and outstanding liability exposure across APAC.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/manager/exposure"><mat-icon>account_balance</mat-icon>Liability exposure</a>
          <a mat-flat-button color="primary" routerLink="/manager/assignment"><mat-icon>assignment_ind</mat-icon>Assign claims</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading management dashboard…</span></div>
      } @else if (dashboard(); as d) {
        <div class="metric-grid metric-grid-5">
          @for (card of cards(); track card.label) {
            <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
          }
        </div>

        <div class="sync-banner">
          <div class="sync-banner-left">
            <span class="sync-dot" [class.live]="!!d.lastExposureUpdateAt"></span>
            <div>
              <strong>Exposure projection</strong>
              <span>
                @if (d.lastExposureUpdateAt) {
                  Last updated {{ formatDateTime(d.lastExposureUpdateAt) }} ({{ timeAgo(d.lastExposureUpdateAt) }}) · asynchronous Kafka projection in MYR
                } @else {
                  No exposure events have been projected yet. Start Kafka and the Exposure Worker to populate this view.
                }
              </span>
            </div>
          </div>
          <a mat-button routerLink="/manager/exposure-history">View history <mat-icon>arrow_forward</mat-icon></a>
        </div>

        <div class="chart-grid">
          <section class="card chart-card">
            <div class="card-header"><div><h2>Claims by status</h2><p>Current pipeline distribution across {{ d.totalClaims }} claims.</p></div></div>
            <app-bar-chart [items]="statusBars()" />
          </section>

          <section class="card chart-card">
            <div class="card-header"><div><h2>Motor vs property</h2><p>Mix of claims by insurance type.</p></div></div>
            <app-donut-chart [items]="typeDonut()" centerLabel="Total claims" [centerValue]="d.totalClaims" />
          </section>

          <section class="card chart-card">
            <div class="card-header"><div><h2>Claims by market</h2><p>Claim volume across the six APAC markets.</p></div></div>
            <app-bar-chart [items]="marketBars()" defaultTone="teal" />
          </section>

          <section class="card chart-card">
            <div class="card-header"><div><h2>Team workload distribution</h2><p>Active claims assigned to each Claims Officer.</p></div><a mat-button routerLink="/manager/workload">Details <mat-icon>arrow_forward</mat-icon></a></div>
            <app-bar-chart [items]="workloadBars()" defaultTone="amber" />
          </section>

          <section class="card chart-card">
            <div class="card-header"><div><h2>Claims processing performance</h2><p>Average days to decision per officer · approval rate.</p></div><a mat-button routerLink="/manager/performance">Details <mat-icon>arrow_forward</mat-icon></a></div>
            <app-bar-chart [items]="performanceBars()" defaultTone="purple" />
          </section>

          <section class="card chart-card">
            <div class="card-header"><div><h2>Outstanding exposure trend</h2><p>Projected reserve, paid and outstanding exposure in MYR over the last 14 days.</p></div><a mat-button routerLink="/manager/exposure-history">History <mat-icon>arrow_forward</mat-icon></a></div>
            <app-trend-chart [points]="trendPoints()" primaryLabel="Outstanding exposure" secondaryLabel="Total paid" />
          </section>
        </div>

        <section class="card">
          <div class="card-header">
            <div><h2>High-value and escalated claims</h2><p>Active claims with a claimed value of at least MYR 25,000, highest first.</p></div>
            <a mat-button routerLink="/manager/claims">All claims <mat-icon>arrow_forward</mat-icon></a>
          </div>
          @if (d.recentHighValueClaims.length === 0) {
            <div class="inline-empty"><mat-icon>inbox</mat-icon><span>No high-value active claims right now.</span></div>
          } @else {
            <div class="table-wrap">
              <table class="data-table">
                <thead>
                  <tr><th>Claim</th><th>Customer</th><th>Market / type</th><th class="text-right">Claimed</th><th class="text-right">Reserve</th><th class="text-right">Exposure</th><th>Priority</th><th>Officer</th><th>Status</th><th></th></tr>
                </thead>
                <tbody>
                  @for (claim of d.recentHighValueClaims; track claim.id) {
                    <tr>
                      <td><a class="table-link" [routerLink]="['/manager/claims', claim.id]">{{ claim.claimNumber }}</a><div class="cell-sub">{{ timeAgo(claim.updatedAt) }}</div></td>
                      <td>{{ claim.customerName }}</td>
                      <td><span class="market-badge">{{ claim.market }}</span> {{ claimTypeLabel(claim.claimType) }}</td>
                      <td class="text-right"><strong>{{ myr(claim.claimedAmountMyr) }}</strong>@if (claim.currency !== 'MYR') { <div class="cell-sub">{{ money(claim.claimedAmount, claim.currency) }}</div> }</td>
                      <td class="text-right">{{ myr(claim.estimatedReserveMyr) }}</td>
                      <td class="text-right"><strong>{{ myr(claim.outstandingExposureMyr) }}</strong></td>
                      <td><span [class]="'chip chip-' + priorityTone(claim.priority)">{{ titleCase(claim.priority) }}</span></td>
                      <td>{{ claim.assignedOfficerName || 'Unassigned' }}</td>
                      <td><span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span></td>
                      <td class="text-right"><a mat-icon-button [routerLink]="['/manager/claims', claim.id]" aria-label="Open claim"><mat-icon>chevron_right</mat-icon></a></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </section>
      }
    </div>
  `,
})
export class ManagerDashboardComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly dashboard = signal<ManagerDashboard | null>(null);
  readonly workload = signal<ManagerWorkload | null>(null);
  readonly performance = signal<ManagerPerformance | null>(null);
  readonly exposure = signal<ExposureResponse | null>(null);
  readonly history = signal<ExposureHistoryResponse | null>(null);

  readonly cards = computed(() => {
    const d = this.dashboard();
    if (!d) return [];
    return [
      { label: 'Total claims', value: d.totalClaims, hint: `${d.settledClaims} settled · ${d.rejectedClaims} rejected`, icon: 'receipt_long', tone: 'navy' },
      { label: 'New claims', value: d.newClaims, hint: 'Waiting for pickup or assignment', icon: 'fiber_new', tone: 'blue' },
      { label: 'Outstanding claims', value: d.outstandingClaims, hint: 'Open across all stages', icon: 'pending_actions', tone: 'amber' },
      { label: 'Pending approval', value: d.pendingApprovalClaims, hint: 'Awaiting an approval decision', icon: 'approval', tone: 'purple' },
      { label: 'Overdue claims', value: d.overdueClaims, hint: 'Open for more than 7 days', icon: 'schedule', tone: d.overdueClaims > 0 ? 'red' : 'slate' },
      { label: 'Total claimed', value: myr(d.totalClaimedMyr), hint: 'All claims, converted to MYR', icon: 'request_quote', tone: 'blue' },
      { label: 'Total estimated reserves', value: myr(d.totalEstimatedReservesMyr), hint: 'Claims database, converted to MYR', icon: 'savings', tone: 'teal' },
      { label: 'Total payments', value: myr(d.totalPaymentsMyr), hint: 'Recorded settlement payments', icon: 'payments', tone: 'green' },
      { label: 'Outstanding liability exposure', value: myr(d.outstandingLiabilityExposureMyr), hint: 'Projected reserve less payments', icon: 'account_balance', tone: 'red' },
      { label: 'Avg. processing time', value: `${d.averageProcessingDays.toFixed(1)} days`, hint: `${d.decidedClaims} decided claims`, icon: 'timer', tone: 'slate' },
    ];
  });

  readonly statusBars = computed<BarItem[]>(() => {
    const d = this.dashboard();
    return d ? d.claimsByStatus.map((item) => ({ label: statusLabel(item.status), value: item.count, display: String(item.count) })) : [];
  });

  readonly typeDonut = computed<DonutItem[]>(() => {
    const d = this.dashboard();
    if (!d) return [];
    return d.claimsByType.map((item, index) => ({
      label: claimTypeLabel(item.claimType),
      value: item.count,
      color: index === 0 ? '#1d5fd6' : '#0f8a5f',
    }));
  });

  readonly marketBars = computed<BarItem[]>(() => {
    const d = this.dashboard();
    return d ? d.claimsByMarket.map((item) => ({ label: item.market, value: item.count, display: `${item.count} claim${item.count === 1 ? '' : 's'}` })) : [];
  });

  readonly workloadBars = computed<BarItem[]>(() => {
    const w = this.workload();
    return w ? w.officers.map((officer) => ({ label: officer.officerName, value: officer.activeClaims, display: `${officer.activeClaims} active` })) : [];
  });

  readonly performanceBars = computed<BarItem[]>(() => {
    const p = this.performance();
    return p
      ? p.officers.map((officer) => ({
          label: officer.officerName,
          value: officer.averageProcessingDays,
          display: `${officer.averageProcessingDays.toFixed(1)}d · ${officer.approvalRate.toFixed(0)}% approved`,
        }))
      : [];
  });

  readonly trendPoints = computed<TrendPoint[]>(() => {
    const history = this.history();
    if (!history) return [];
    return history.trend.map((point) => ({
      label: this.shortDate(point.date),
      value: point.outstandingExposureMyr,
      secondary: point.totalPaidMyr,
    }));
  });

  readonly formatDateTime = formatDateTime;
  readonly timeAgo = timeAgo;
  readonly myr = myr;
  readonly money = money;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly priorityTone = priorityTone;
  readonly claimTypeLabel = claimTypeLabel;
  readonly titleCase = titleCase;

  ngOnInit(): void {
    void this.load();
  }

  shortDate(value: string): string {
    const date = new Date(`${value}T00:00:00Z`);
    return new Intl.DateTimeFormat('en-MY', { day: '2-digit', month: 'short', timeZone: 'UTC' }).format(date);
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const [dashboard, workload, performance, exposure, history] = await Promise.all([
        firstValueFrom(this.api.getManagerDashboard()),
        firstValueFrom(this.api.getManagerWorkload()),
        firstValueFrom(this.api.getManagerPerformance()),
        firstValueFrom(this.api.getManagerExposure()),
        firstValueFrom(this.api.getManagerExposureHistory({ days: 14 })),
      ]);
      this.dashboard.set(dashboard);
      this.workload.set(workload);
      this.performance.set(performance);
      this.exposure.set(exposure);
      this.history.set(history);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
