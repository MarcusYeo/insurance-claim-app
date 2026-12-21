import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage, myr } from '../../core/format';
import { ManagerPerformance } from '../../core/models';
import { BarChartComponent, BarItem } from '../../shared/bar-chart.component';
import { MetricCardComponent } from '../../shared/metric-card.component';

@Component({
  selector: 'app-manager-performance',
  imports: [RouterLink, ReactiveFormsModule, MatButtonModule, MatIconModule, MatFormFieldModule, MatInputModule, MetricCardComponent, BarChartComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal</div>
          <h1>Staff performance</h1>
          <p>Processing times, approval rates and outcomes for each Claims Officer.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/manager/workload"><mat-icon>groups</mat-icon>Team workload</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      <form [formGroup]="filterForm" (ngSubmit)="applyFilters()" class="filter-bar card">
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Claims submitted from</mat-label>
          <input matInput type="date" formControlName="from" />
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Claims submitted to</mat-label>
          <input matInput type="date" formControlName="to" />
        </mat-form-field>
        <div class="filter-actions">
          <button mat-flat-button color="primary" type="submit"><mat-icon>filter_alt</mat-icon>Apply period</button>
          <button mat-stroked-button type="button" (click)="resetFilters()">All time</button>
        </div>
        <div class="filter-summary">
          <strong>{{ periodLabel() }}</strong>
          <span>claims created in period</span>
        </div>
      </form>

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading staff performance…</span></div>
      } @else if (performance(); as p) {
        <div class="metric-grid">
          @for (card of cards(); track card.label) {
            <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
          }
        </div>

        <div class="chart-grid two">
          <section class="card chart-card">
            <div class="card-header"><div><h2>Average processing time</h2><p>Days from claim submission to approval or rejection.</p></div></div>
            <app-bar-chart [items]="processingBars()" defaultTone="purple" />
          </section>
          <section class="card chart-card">
            <div class="card-header"><div><h2>Approval rate</h2><p>Approved claims as a share of decided claims.</p></div></div>
            <app-bar-chart [items]="approvalBars()" defaultTone="teal" />
          </section>
        </div>

        <section class="card">
          <div class="card-header"><div><h2>Officer performance detail</h2><p>Decided claims and financial outcomes for the selected period.</p></div></div>
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Claims Officer</th>
                  <th class="text-right">Claims handled</th>
                  <th class="text-right">Approved</th>
                  <th class="text-right">Rejected</th>
                  <th class="text-right">Settled</th>
                  <th class="text-right">Active</th>
                  <th class="text-right">Approval rate</th>
                  <th class="text-right">Avg. processing time</th>
                  <th class="text-right">Approved value (MYR)</th>
                  <th class="text-right">Paid (MYR)</th>
                </tr>
              </thead>
              <tbody>
                @for (officer of p.officers; track officer.officerId) {
                  <tr>
                    <td><strong>{{ officer.officerName }}</strong></td>
                    <td class="text-right">{{ officer.totalClaimsHandled }}</td>
                    <td class="text-right">{{ officer.approved }}</td>
                    <td class="text-right">{{ officer.rejected }}</td>
                    <td class="text-right">{{ officer.settled }}</td>
                    <td class="text-right">{{ officer.active }}</td>
                    <td class="text-right"><strong>{{ officer.approvalRate.toFixed(1) }}%</strong></td>
                    <td class="text-right">{{ officer.averageProcessingDays.toFixed(1) }} days</td>
                    <td class="text-right">{{ myr(officer.totalApprovedMyr) }}</td>
                    <td class="text-right">{{ myr(officer.totalPaidMyr) }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <div class="chart-footnote">Average processing time is measured from claim submission to the first approval or rejection decision. {{ p.totalDecidedClaims }} decided claims in the selected period.</div>
        </section>
      }
    </div>
  `,
})
export class ManagerPerformanceComponent {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly performance = signal<ManagerPerformance | null>(null);

  readonly filterForm = this.fb.nonNullable.group({
    from: [''],
    to: [''],
  });

  readonly cards = computed(() => {
    const p = this.performance();
    if (!p) return [];
    const totalApproved = p.officers.reduce((sum, item) => sum + item.approved, 0);
    const totalRejected = p.officers.reduce((sum, item) => sum + item.rejected, 0);
    const totalActive = p.officers.reduce((sum, item) => sum + item.active, 0);
    return [
      { label: 'Team avg. processing time', value: `${p.teamAverageProcessingDays.toFixed(1)} days`, hint: 'Submission to decision', icon: 'timer', tone: 'purple' },
      { label: 'Team approval rate', value: `${p.teamApprovalRate.toFixed(1)}%`, hint: `${totalApproved} approved · ${totalRejected} rejected`, icon: 'verified', tone: 'teal' },
      { label: 'Decided claims', value: p.totalDecidedClaims, hint: 'Approved or rejected in period', icon: 'gavel', tone: 'navy' },
      { label: 'Active in period', value: totalActive, hint: 'Still open from this cohort', icon: 'pending_actions', tone: 'amber' },
    ];
  });

  readonly processingBars = computed<BarItem[]>(() => {
    const p = this.performance();
    return p ? p.officers.map((officer) => ({ label: officer.officerName, value: officer.averageProcessingDays, display: `${officer.averageProcessingDays.toFixed(1)} days` })) : [];
  });

  readonly approvalBars = computed<BarItem[]>(() => {
    const p = this.performance();
    return p ? p.officers.map((officer) => ({ label: officer.officerName, value: officer.approvalRate, display: `${officer.approvalRate.toFixed(1)}%` })) : [];
  });

  readonly periodLabel = computed(() => {
    const p = this.performance();
    if (!p || (!p.from && !p.to)) return 'All time';
    const fmt = (value: string | null | undefined) => (value ? new Date(value).toLocaleDateString('en-MY', { day: '2-digit', month: 'short', year: 'numeric' }) : 'start');
    return `${fmt(p.from)} – ${fmt(p.to)}`;
  });

  readonly myr = myr;

  ngOnInit(): void {
    void this.load();
  }

  applyFilters(): void {
    void this.load();
  }

  resetFilters(): void {
    this.filterForm.reset({ from: '', to: '' });
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const raw = this.filterForm.getRawValue();
      this.performance.set(
        await firstValueFrom(
          this.api.getManagerPerformance({
            from: raw.from ? `${raw.from}T00:00:00Z` : undefined,
            to: raw.to ? `${raw.to}T23:59:59Z` : undefined,
          })
        )
      );
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
