import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  formatDate,
  money,
  myr,
  priorityTone,
  statusLabel,
  statusTone,
  timeAgo,
  titleCase,
} from '../../core/format';
import { ClaimSummary, OfficerDashboard } from '../../core/models';
import { MetricCardComponent } from '../../shared/metric-card.component';

@Component({
  selector: 'app-officer-dashboard',
  imports: [RouterLink, MatButtonModule, MatIconModule, MetricCardComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims officer portal</div>
          <h1>My claims desk</h1>
          <p>Pick up incoming claims and move your assigned work towards a decision.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/officer/assigned"><mat-icon>assignment</mat-icon>My assigned claims</a>
          <a mat-flat-button color="primary" routerLink="/officer/queue"><mat-icon>inbox</mat-icon>Open incoming queue</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading your workload…</span></div>
      } @else if (dashboard(); as data) {
        <div class="metric-grid">
          @for (card of cards(); track card.label) {
            <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
          }
        </div>

        <div class="content-grid content-grid-wide">
          <section class="card">
            <div class="card-header">
              <div><h2>Recently updated assigned claims</h2><p>Your active caseload, most recently touched first.</p></div>
              <a mat-button routerLink="/officer/assigned">View all <mat-icon>arrow_forward</mat-icon></a>
            </div>
            @if (assignedPreview().length === 0) {
              <div class="empty-state">
                <div class="empty-icon"><mat-icon>assignment</mat-icon></div>
                <h3>No assigned claims yet</h3>
                <p>Pick up a claim from the incoming queue to start working on it.</p>
                <a mat-flat-button color="primary" routerLink="/officer/queue">Go to incoming queue</a>
              </div>
            } @else {
              <div class="table-wrap">
                <table class="data-table">
                  <thead>
                    <tr>
                      <th>Claim</th>
                      <th>Customer</th>
                      <th class="text-right">Claimed</th>
                      <th>Priority</th>
                      <th>Status</th>
                      <th></th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (claim of assignedPreview(); track claim.id) {
                      <tr>
                        <td>
                          <a class="table-link" [routerLink]="['/officer/claims', claim.id]">{{ claim.claimNumber }}</a>
                          <div class="cell-sub">{{ claim.market }} · {{ timeAgo(claim.updatedAt) }}</div>
                        </td>
                        <td>{{ claim.customerName }}</td>
                        <td class="text-right"><strong>{{ money(claim.claimedAmount, claim.currency) }}</strong><div class="cell-sub">{{ myr(claim.claimedAmountMyr) }}</div></td>
                        <td><span [class]="'chip chip-' + priorityTone(claim.priority)">{{ titleCase(claim.priority) }}</span></td>
                        <td><span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span></td>
                        <td class="text-right"><a mat-icon-button [routerLink]="['/officer/claims', claim.id]" aria-label="Open claim"><mat-icon>chevron_right</mat-icon></a></td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            }
          </section>

          <aside class="stack">
            <section class="card authority-card">
              <div class="card-header"><div><h2>Your approval authority</h2><p>Delegated limit per claim, converted to MYR.</p></div></div>
              <div class="authority-amount">{{ myr(data.approvalLimitMyr) }}</div>
              <p class="muted small">Claims above this approved amount must be escalated to a Claims Manager. You can still assess, set reserves and recommend a settlement.</p>
              <div class="authority-note"><mat-icon>info</mat-icon><span>Reserve and payment totals are never aggregated in the officer portal.</span></div>
            </section>

            <section class="callout callout-info">
              <div class="callout-icon"><mat-icon>lock</mat-icon></div>
              <div>
                <strong>Operational view only</strong>
                <p>Your portal shows only the financial details of individual claims you are processing. Consolidated liability exposure and management reports are restricted to Claims Managers.</p>
              </div>
            </section>
          </aside>
        </div>
      }
    </div>
  `,
})
export class OfficerDashboardComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly dashboard = signal<OfficerDashboard | null>(null);
  readonly assignedPreview = signal<ClaimSummary[]>([]);

  readonly cards = computed(() => {
    const data = this.dashboard();
    if (!data) return [];
    return [
      { label: 'Total assigned claims', value: data.totalAssignedClaims, hint: 'Active in your caseload', icon: 'assignment', tone: 'navy' },
      { label: 'New claims in queue', value: data.newClaimsInQueue, hint: 'Unassigned, ready to pick up', icon: 'inbox', tone: 'blue' },
      { label: 'Under assessment', value: data.underAssessmentClaims, hint: 'Assessment in progress', icon: 'fact_check', tone: 'amber' },
      { label: 'Pending documents', value: data.pendingDocumentsClaims, hint: 'Waiting for customer information', icon: 'mark_email_unread', tone: data.pendingDocumentsClaims > 0 ? 'orange' : 'slate' },
      { label: 'Pending approval', value: data.pendingApprovalClaims, hint: 'Awaiting a decision', icon: 'pending_actions', tone: 'purple' },
      { label: 'Overdue claims', value: data.overdueClaims, hint: 'Open for more than 7 days', icon: 'schedule', tone: data.overdueClaims > 0 ? 'red' : 'slate' },
      { label: 'High-value claims', value: data.highValueClaims, hint: 'Claimed ≥ MYR 25,000', icon: 'priority_high', tone: 'red' },
    ];
  });

  readonly claimTypeLabel = claimTypeLabel;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly priorityTone = priorityTone;
  readonly titleCase = titleCase;
  readonly timeAgo = timeAgo;
  readonly money = money;
  readonly myr = myr;
  readonly formatDate = formatDate;

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const [dashboard, assigned] = await Promise.all([
        firstValueFrom(this.api.getOfficerDashboard()),
        firstValueFrom(this.api.getAssigned({ page: 1, pageSize: 5 })),
      ]);
      this.dashboard.set(dashboard);
      this.assignedPreview.set(assigned.items);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
