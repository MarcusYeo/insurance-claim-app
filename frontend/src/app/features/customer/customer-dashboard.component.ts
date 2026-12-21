import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  formatDate,
  money,
  statusLabel,
  statusTone,
  timeAgo,
} from '../../core/format';
import { CustomerDashboard } from '../../core/models';
import { MetricCardComponent } from '../../shared/metric-card.component';

@Component({
  selector: 'app-customer-dashboard',
  imports: [RouterLink, MatButtonModule, MatIconModule, MetricCardComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Customer portal</div>
          <h1>Welcome back, {{ firstName() }}</h1>
          <p>Track your motor and property claims across APAC in one place.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/customer/claims"><mat-icon>receipt_long</mat-icon>My claims</a>
          <a mat-flat-button color="primary" routerLink="/customer/claims/new"><mat-icon>add</mat-icon>Submit a claim</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading your dashboard…</span></div>
      } @else if (dashboard(); as data) {
        <div class="metric-grid">
          @for (card of cards(); track card.label) {
            <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
          }
        </div>

        <div class="content-grid content-grid-wide">
          <section class="card">
            <div class="card-header">
              <div>
                <h2>Recent claims</h2>
                <p>Your latest submissions and status changes.</p>
              </div>
              <a mat-button routerLink="/customer/claims">View all <mat-icon>arrow_forward</mat-icon></a>
            </div>
            @if (data.recentClaims.length === 0) {
              <div class="empty-state">
                <div class="empty-icon"><mat-icon>receipt_long</mat-icon></div>
                <h3>No claims yet</h3>
                <p>When something happens, submit a motor or property claim against an active policy.</p>
                <a mat-flat-button color="primary" routerLink="/customer/claims/new">Submit your first claim</a>
              </div>
            } @else {
              <div class="table-wrap">
                <table class="data-table">
                  <thead>
                    <tr>
                      <th>Claim</th>
                      <th>Type</th>
                      <th>Incident</th>
                      <th class="text-right">Claimed</th>
                      <th>Status</th>
                      <th>Updated</th>
                      <th></th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (claim of data.recentClaims; track claim.id) {
                      <tr>
                        <td>
                          <a class="table-link" [routerLink]="['/customer/claims', claim.id]">{{ claim.claimNumber }}</a>
                          <div class="cell-sub">{{ claim.policyNumber }}</div>
                        </td>
                        <td><span class="type-pill"><mat-icon>{{ claim.claimType === 'MOTOR' ? 'directions_car' : 'home_work' }}</mat-icon>{{ claimTypeLabel(claim.claimType) }}</span></td>
                        <td>{{ formatDate(claim.incidentDate) }}</td>
                        <td class="text-right"><strong>{{ money(claim.claimedAmount, claim.currency) }}</strong><div class="cell-sub">{{ money(claim.claimedAmountMyr, 'MYR') }}</div></td>
                        <td><span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span></td>
                        <td>{{ timeAgo(claim.updatedAt) }}</td>
                        <td class="text-right"><a mat-icon-button [routerLink]="['/customer/claims', claim.id]" aria-label="Open claim"><mat-icon>chevron_right</mat-icon></a></td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            }
          </section>

          <aside class="stack">
            <section class="card quick-card">
              <div class="card-header"><div><h2>Quick actions</h2></div></div>
              <div class="quick-list">
                <a routerLink="/customer/policies" class="quick-action">
                  <span class="quick-icon blue"><mat-icon>policy</mat-icon></span>
                  <span><strong>View my policies</strong><small>Motor and property cover</small></span>
                  <mat-icon>chevron_right</mat-icon>
                </a>
                <a routerLink="/customer/claims/new" class="quick-action">
                  <span class="quick-icon red"><mat-icon>add_circle</mat-icon></span>
                  <span><strong>Submit a claim</strong><small>Choose an active policy</small></span>
                  <mat-icon>chevron_right</mat-icon>
                </a>
                <a routerLink="/customer/profile" class="quick-action">
                  <span class="quick-icon teal"><mat-icon>person</mat-icon></span>
                  <span><strong>My profile</strong><small>Contact and account details</small></span>
                  <mat-icon>chevron_right</mat-icon>
                </a>
              </div>
            </section>
            @if (data.pendingInformationClaims > 0) {
              <section class="callout callout-warning">
                <div class="callout-icon"><mat-icon>mark_email_unread</mat-icon></div>
                <div>
                  <strong>{{ data.pendingInformationClaims }} claim{{ data.pendingInformationClaims > 1 ? 's need' : ' needs' }} your response</strong>
                  <p>Open the claim to read the officer's request and upload the requested documents.</p>
                  <a mat-stroked-button routerLink="/customer/claims">Review claims</a>
                </div>
              </section>
            }
          </aside>
        </div>
      }
    </div>
  `,
})
export class CustomerDashboardComponent {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly dashboard = signal<CustomerDashboard | null>(null);
  readonly firstName = computed(() => (this.auth.user()?.fullName ?? 'there').split(' ')[0]);

  readonly cards = computed(() => {
    const data = this.dashboard();
    if (!data) return [];
    return [
      { label: 'Active policies', value: data.activePolicies, hint: 'Ready for new claims', icon: 'verified', tone: 'navy' },
      { label: 'Total claims', value: data.totalSubmittedClaims, hint: 'All time submissions', icon: 'receipt_long', tone: 'blue' },
      { label: 'Under assessment', value: data.underAssessmentClaims, hint: 'Being reviewed by Chubb', icon: 'fact_check', tone: 'amber' },
      { label: 'Information required', value: data.pendingInformationClaims, hint: 'Action needed from you', icon: 'mark_email_unread', tone: data.pendingInformationClaims > 0 ? 'red' : 'slate' },
      { label: 'Approved claims', value: data.approvedClaims, hint: 'Approved or settled', icon: 'verified_user', tone: 'teal' },
      { label: 'Settled claims', value: data.settledClaims, hint: 'Payment completed', icon: 'task_alt', tone: 'green' },
      { label: 'Rejected claims', value: data.rejectedClaims, hint: 'Not covered by policy', icon: 'block', tone: 'slate' },
    ];
  });

  readonly formatDate = formatDate;
  readonly money = money;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly claimTypeLabel = claimTypeLabel;
  readonly timeAgo = timeAgo;

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.dashboard.set(await firstValueFrom(this.api.getCustomerDashboard()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
