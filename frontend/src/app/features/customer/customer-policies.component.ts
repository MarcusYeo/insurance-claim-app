import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage, formatDate, marketName, money, titleCase } from '../../core/format';
import { Policy } from '../../core/models';

type PolicyFilter = 'ALL' | 'MOTOR' | 'PROPERTY';

@Component({
  selector: 'app-customer-policies',
  imports: [MatButtonModule, MatIconModule, RouterLink],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Customer portal</div>
          <h1>My insurance policies</h1>
          <p>Motor and property policies registered to your customer profile.</p>
        </div>
        <div class="page-actions">
          <a mat-flat-button color="primary" routerLink="/customer/claims/new"><mat-icon>add</mat-icon>Submit a claim</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      <div class="segmented-row">
        @for (option of filterOptions; track option.value) {
          <button type="button" class="segment" [class.active]="filter() === option.value" (click)="filter.set(option.value)">
            {{ option.label }}
            <span class="segment-count">{{ countFor(option.value) }}</span>
          </button>
        }
        <div class="segmented-spacer"></div>
        <span class="muted-note"><mat-icon>info</mat-icon>Policies are pre-registered by Chubb for this demo.</span>
      </div>

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading your policies…</span></div>
      } @else if (filtered().length === 0) {
        <div class="empty-state card">
          <div class="empty-icon"><mat-icon>policy</mat-icon></div>
          <h3>No policies in this view</h3>
          <p>Try another policy type filter.</p>
        </div>
      } @else {
        <div class="policy-grid">
          @for (policy of filtered(); track policy.id) {
            <article class="card policy-card" [class.policy-inactive]="!policy.isCurrentlyActive">
              <div class="policy-card-top">
                <div class="policy-type-icon" [class.motor]="policy.policyType === 'MOTOR'" [class.property]="policy.policyType === 'PROPERTY'">
                  <mat-icon>{{ policy.policyType === 'MOTOR' ? 'directions_car' : 'home_work' }}</mat-icon>
                </div>
                <div class="policy-title">
                  <div class="policy-number">{{ policy.policyNumber }}</div>
                  <h2>{{ policy.productName }}</h2>
                </div>
                <span [class]="'chip chip-' + policyTone(policy)">{{ policyStatus(policy) }}</span>
              </div>

              <p class="policy-risk"><mat-icon>place</mat-icon>{{ policy.riskDescription }}</p>

              <div class="policy-details">
                <div>
                  <span class="detail-label">Coverage limit</span>
                  <strong>{{ money(policy.coverageLimit, policy.currency) }}</strong>
                  @if (policy.currency !== 'MYR') {
                    <small>≈ {{ money(policy.coverageLimitMyr, 'MYR') }}</small>
                  }
                </div>
                <div>
                  <span class="detail-label">Excess</span>
                  <strong>{{ money(policy.excess, policy.currency) }}</strong>
                </div>
                <div>
                  <span class="detail-label">Coverage period</span>
                  <strong>{{ formatDate(policy.startDate) }} – {{ formatDate(policy.endDate) }}</strong>
                </div>
                <div>
                  <span class="detail-label">Market / type</span>
                  <strong>{{ marketName(policy.market) }} · {{ titleCase(policy.policyType) }}</strong>
                </div>
              </div>

              <div class="policy-footer">
                <span class="policy-claims"><mat-icon>receipt_long</mat-icon>{{ policy.claimsCount }} claim{{ policy.claimsCount === 1 ? '' : 's' }} linked</span>
                @if (policy.isCurrentlyActive) {
                  <a mat-flat-button color="primary" [routerLink]="['/customer/claims/new']" [queryParams]="{ policyId: policy.id }">
                    <mat-icon>add</mat-icon>Submit claim
                  </a>
                } @else {
                  <span class="policy-ineligible"><mat-icon>lock</mat-icon>Not eligible for new claims</span>
                }
              </div>
            </article>
          }
        </div>
      }
    </div>
  `,
})
export class CustomerPoliciesComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly policies = signal<Policy[]>([]);
  readonly filter = signal<PolicyFilter>('ALL');

  readonly filterOptions: { value: PolicyFilter; label: string }[] = [
    { value: 'ALL', label: 'All policies' },
    { value: 'MOTOR', label: 'Motor' },
    { value: 'PROPERTY', label: 'Property' },
  ];

  readonly filtered = computed(() => {
    const current = this.filter();
    return current === 'ALL' ? this.policies() : this.policies().filter((policy) => policy.policyType === current);
  });

  readonly formatDate = formatDate;
  readonly money = money;
  readonly marketName = marketName;
  readonly titleCase = titleCase;

  ngOnInit(): void {
    void this.load();
  }

  countFor(filter: PolicyFilter): number {
    return filter === 'ALL' ? this.policies().length : this.policies().filter((policy) => policy.policyType === filter).length;
  }

  policyStatus(policy: Policy): string {
    switch (policy.status) {
      case 'ACTIVE':
        return 'Active';
      case 'EXPIRED':
        return 'Expired';
      case 'NOT_YET_ACTIVE':
        return 'Not yet active';
      default:
        return 'Inactive';
    }
  }

  policyTone(policy: Policy): string {
    switch (policy.status) {
      case 'ACTIVE':
        return 'success';
      case 'EXPIRED':
        return 'neutral';
      default:
        return 'danger';
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.policies.set(await firstValueFrom(this.api.getMyPolicies()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
