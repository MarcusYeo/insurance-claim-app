import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage, formatDateTime, myr, timeAgo } from '../../core/format';
import { ManagerWorkload } from '../../core/models';
import { BarChartComponent, BarItem } from '../../shared/bar-chart.component';
import { MetricCardComponent } from '../../shared/metric-card.component';

@Component({
  selector: 'app-manager-workload',
  imports: [RouterLink, MatButtonModule, MatIconModule, MetricCardComponent, BarChartComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal</div>
          <h1>Team workload</h1>
          <p>Caseload distribution, overdue work and financial exposure held by each Claims Officer.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/manager/assignment"><mat-icon>assignment_ind</mat-icon>Assignment board</a>
          <a mat-flat-button color="primary" routerLink="/manager/performance"><mat-icon>monitoring</mat-icon>Staff performance</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading team workload…</span></div>
      } @else if (workload(); as w) {
        <div class="metric-grid">
          @for (card of cards(); track card.label) {
            <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
          }
        </div>

        <div class="content-grid content-grid-wide">
          <section class="card chart-card">
            <div class="card-header"><div><h2>Workload distribution</h2><p>Active claims assigned to each officer.</p></div></div>
            <app-bar-chart [items]="workloadBars()" defaultTone="amber" />
            <div class="chart-footnote">Generated {{ formatDateTime(w.generatedAt) }} · {{ timeAgo(w.generatedAt) }}</div>
          </section>

          <section class="card">
            <div class="card-header"><div><h2>Capacity signals</h2><p>Where attention may be needed.</p></div></div>
            <div class="insight-list">
              @for (officer of w.officers; track officer.officerId) {
                <div class="insight-row">
                  <div class="avatar">{{ officer.officerName.slice(0, 1) }}</div>
                  <div class="insight-text">
                    <strong>{{ officer.officerName }}</strong>
                    <span>{{ officer.activeClaims }} active · {{ officer.overdueClaims }} overdue · {{ officer.pendingApprovalClaims }} pending approval</span>
                  </div>
                  <span [class]="'chip chip-' + (officer.overdueClaims > 0 ? 'danger' : officer.activeClaims >= 4 ? 'orange' : 'success')">
                    {{ officer.overdueClaims > 0 ? 'Overdue work' : officer.activeClaims >= 4 ? 'High load' : 'Balanced' }}
                  </span>
                </div>
              }
            </div>
          </section>
        </div>

        <section class="card">
          <div class="card-header"><div><h2>Officer workload detail</h2><p>Counts and financial exposure of active claims per officer, converted to MYR.</p></div></div>
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Claims Officer</th>
                  <th class="text-right">Active claims</th>
                  <th class="text-right">Under assessment</th>
                  <th class="text-right">Pending info</th>
                  <th class="text-right">Pending approval</th>
                  <th class="text-right">Overdue</th>
                  <th class="text-right">High value</th>
                  <th class="text-right">Closed</th>
                  <th class="text-right">Reserve (active)</th>
                  <th class="text-right">Paid (active)</th>
                  <th class="text-right">Exposure (active)</th>
                </tr>
              </thead>
              <tbody>
                @for (officer of w.officers; track officer.officerId) {
                  <tr>
                    <td><strong>{{ officer.officerName }}</strong><div class="cell-sub">{{ officer.email }} · approval limit {{ myr(officer.approvalLimitMyr) }}</div></td>
                    <td class="text-right"><strong>{{ officer.activeClaims }}</strong></td>
                    <td class="text-right">{{ officer.underAssessmentClaims }}</td>
                    <td class="text-right">{{ officer.pendingInformationClaims }}</td>
                    <td class="text-right">{{ officer.pendingApprovalClaims }}</td>
                    <td class="text-right" [class.danger-text]="officer.overdueClaims > 0">{{ officer.overdueClaims }}</td>
                    <td class="text-right">{{ officer.highValueClaims }}</td>
                    <td class="text-right">{{ officer.closedClaims }}</td>
                    <td class="text-right">{{ myr(officer.totalReserveMyr) }}</td>
                    <td class="text-right">{{ myr(officer.totalPaidMyr) }}</td>
                    <td class="text-right"><strong>{{ myr(officer.outstandingExposureMyr) }}</strong></td>
                  </tr>
                }
              </tbody>
              <tfoot>
                <tr>
                  <td><strong>Team total</strong></td>
                  <td class="text-right"><strong>{{ w.officers.length ? sum('activeClaims') : 0 }}</strong></td>
                  <td class="text-right">{{ sum('underAssessmentClaims') }}</td>
                  <td class="text-right">{{ sum('pendingInformationClaims') }}</td>
                  <td class="text-right">{{ sum('pendingApprovalClaims') }}</td>
                  <td class="text-right">{{ sum('overdueClaims') }}</td>
                  <td class="text-right">{{ sum('highValueClaims') }}</td>
                  <td class="text-right">{{ sum('closedClaims') }}</td>
                  <td class="text-right">{{ myr(sum('totalReserveMyr')) }}</td>
                  <td class="text-right">{{ myr(sum('totalPaidMyr')) }}</td>
                  <td class="text-right"><strong>{{ myr(sum('outstandingExposureMyr')) }}</strong></td>
                </tr>
              </tfoot>
            </table>
          </div>
        </section>
      }
    </div>
  `,
})
export class ManagerWorkloadComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly workload = signal<ManagerWorkload | null>(null);

  readonly cards = computed(() => {
    const w = this.workload();
    if (!w) return [];
    const busiest = [...w.officers].sort((a, b) => b.activeClaims - a.activeClaims)[0];
    const overdue = w.officers.reduce((sum, item) => sum + item.overdueClaims, 0);
    const pendingInfo = w.officers.reduce((sum, item) => sum + item.pendingInformationClaims, 0);
    return [
      { label: 'Total active claims', value: w.totalActiveClaims, hint: 'Open across all officers', icon: 'folder_open', tone: 'navy' },
      { label: 'Unassigned new claims', value: w.unassignedNewClaims, hint: 'Waiting for assignment', icon: 'inbox', tone: w.unassignedNewClaims > 0 ? 'orange' : 'slate' },
      { label: 'Active claims officers', value: w.officers.length, hint: 'APAC team', icon: 'groups', tone: 'blue' },
      { label: 'Highest caseload', value: busiest ? busiest.officerName : '—', hint: busiest ? `${busiest.activeClaims} active claims` : 'No officers', icon: 'person', tone: 'amber' },
      { label: 'Overdue across team', value: overdue, hint: 'Open more than 7 days', icon: 'schedule', tone: overdue > 0 ? 'red' : 'slate' },
      { label: 'Awaiting customer info', value: pendingInfo, hint: 'Pending information requests', icon: 'mark_email_unread', tone: 'purple' },
    ];
  });

  readonly workloadBars = computed<BarItem[]>(() => {
    const w = this.workload();
    return w ? w.officers.map((officer) => ({ label: officer.officerName, value: officer.activeClaims, display: `${officer.activeClaims} active` })) : [];
  });

  readonly formatDateTime = formatDateTime;
  readonly timeAgo = timeAgo;
  readonly myr = myr;

  ngOnInit(): void {
    void this.load();
  }

  sum(field: 'activeClaims' | 'underAssessmentClaims' | 'pendingInformationClaims' | 'pendingApprovalClaims' | 'overdueClaims' | 'highValueClaims' | 'closedClaims' | 'totalReserveMyr' | 'totalPaidMyr' | 'outstandingExposureMyr'): number {
    return (this.workload()?.officers ?? []).reduce((total, officer) => total + Number(officer[field] ?? 0), 0);
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.workload.set(await firstValueFrom(this.api.getManagerWorkload()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
