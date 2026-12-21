import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage, formatDate, marketName, money, titleCase } from '../../core/format';
import { Policy } from '../../core/models';

@Component({
  selector: 'app-customer-claim-new',
  imports: [
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
    RouterLink,
  ],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <a class="back-link" routerLink="/customer/claims"><mat-icon>arrow_back</mat-icon>Back to my claims</a>
          <div class="eyebrow">Customer portal</div>
          <h1>Submit a new claim</h1>
          <p>Select an active policy, tell us what happened and upload any supporting evidence.</p>
        </div>
      </div>

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading your eligible policies…</span></div>
      } @else if (eligiblePolicies().length === 0) {
        <div class="empty-state card">
          <div class="empty-icon"><mat-icon>policy</mat-icon></div>
          <h3>No active policies available</h3>
          <p>You need an active policy that covers the incident date before submitting a claim.</p>
          <a mat-flat-button color="primary" routerLink="/customer/policies">View my policies</a>
        </div>
      } @else {
        <div class="content-grid content-grid-form">
          <section class="card">
            <div class="card-header">
              <div>
                <h2>Incident and claim details</h2>
                <p>All fields are validated against the selected policy.</p>
              </div>
            </div>

            <form [formGroup]="form" (ngSubmit)="submit()" class="form-stack">
              <mat-form-field appearance="outline" class="full-width">
                <mat-label>Eligible insurance policy</mat-label>
                <mat-icon matPrefix>policy</mat-icon>
                <mat-select formControlName="policyId" (selectionChange)="onPolicyChange($event.value)" placeholder="Select an active policy">
                  @for (policy of eligiblePolicies(); track policy.id) {
                    <mat-option [value]="policy.id">
                      {{ policy.policyNumber }} · {{ policy.productName }} ({{ titleCase(policy.policyType) }})
                    </mat-option>
                  }
                </mat-select>
                @if (form.controls.policyId.touched && form.controls.policyId.invalid) {
                  <mat-error>Select a policy to continue.</mat-error>
                }
              </mat-form-field>

              <div class="form-row">
                <mat-form-field appearance="outline" class="full-width">
                  <mat-label>Claim type</mat-label>
                  <mat-icon matPrefix>{{ form.controls.claimType.value === 'PROPERTY' ? 'home_work' : 'directions_car' }}</mat-icon>
                  <input matInput formControlName="claimType" readonly />
                  <mat-hint>Matched automatically to your policy type.</mat-hint>
                </mat-form-field>

                <mat-form-field appearance="outline" class="full-width">
                  <mat-label>Date of incident</mat-label>
                  <input
                    matInput
                    type="date"
                    formControlName="incidentDate"
                    [min]="selectedPolicy()?.startDate || ''"
                    [max]="today"
                  />
                  @if (selectedPolicy(); as policy) {
                    <mat-hint>Covered from {{ formatDate(policy.startDate) }} to {{ formatDate(policy.endDate) }}.</mat-hint>
                  }
                </mat-form-field>
              </div>

              <mat-form-field appearance="outline" class="full-width">
                <mat-label>Claimed amount</mat-label>
                <span matPrefix class="currency-prefix">{{ selectedPolicy()?.currency || 'MYR' }}&nbsp;</span>
                <input matInput type="number" min="1" step="0.01" formControlName="claimedAmount" placeholder="0.00" />
                @if (selectedPolicy(); as policy) {
                  <mat-hint>Maximum coverage limit: {{ money(policy.coverageLimit, policy.currency) }}</mat-hint>
                }
                @if (form.controls.claimedAmount.touched && form.controls.claimedAmount.invalid) {
                  <mat-error>Enter a claimed amount greater than zero.</mat-error>
                }
              </mat-form-field>

              <mat-form-field appearance="outline" class="full-width">
                <mat-label>What happened?</mat-label>
                <textarea
                  matInput
                  rows="6"
                  formControlName="description"
                  maxlength="4000"
                  placeholder="Describe the incident, damage and any third parties involved…"
                ></textarea>
                <mat-hint align="end">{{ form.controls.description.value.length }} / 4000</mat-hint>
                @if (form.controls.description.touched && form.controls.description.invalid) {
                  <mat-error>Please provide at least 10 characters describing the incident.</mat-error>
                }
              </mat-form-field>

              @if (error()) {
                <div class="alert alert-danger" role="alert"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
              }

              <div class="form-actions">
                <a mat-stroked-button routerLink="/customer/claims">Cancel</a>
                <button mat-flat-button color="primary" type="submit" [disabled]="submitting()">
                  @if (submitting()) {
                    <mat-spinner diameter="18"></mat-spinner>
                  } @else {
                    <mat-icon>send</mat-icon>
                  }
                  <span>{{ submitting() ? 'Submitting claim…' : 'Submit claim' }}</span>
                </button>
              </div>
            </form>
          </section>

          <aside class="stack">
            @if (selectedPolicy(); as policy) {
              <section class="card policy-summary-card">
                <div class="policy-summary-head">
                  <div class="policy-type-icon" [class.motor]="policy.policyType === 'MOTOR'" [class.property]="policy.policyType === 'PROPERTY'">
                    <mat-icon>{{ policy.policyType === 'MOTOR' ? 'directions_car' : 'home_work' }}</mat-icon>
                  </div>
                  <div>
                    <div class="eyebrow">Selected policy</div>
                    <h2>{{ policy.policyNumber }}</h2>
                  </div>
                </div>
                <div class="detail-grid single">
                  <div class="detail-item"><span class="detail-label">Product</span><span class="detail-value">{{ policy.productName }}</span></div>
                  <div class="detail-item"><span class="detail-label">Insured risk</span><span class="detail-value">{{ policy.riskDescription }}</span></div>
                  <div class="detail-item"><span class="detail-label">Market</span><span class="detail-value">{{ marketName(policy.market) }} ({{ policy.market }})</span></div>
                  <div class="detail-item"><span class="detail-label">Coverage period</span><span class="detail-value">{{ formatDate(policy.startDate) }} – {{ formatDate(policy.endDate) }}</span></div>
                  <div class="detail-item"><span class="detail-label">Coverage limit</span><span class="detail-value">{{ money(policy.coverageLimit, policy.currency) }}</span></div>
                  <div class="detail-item"><span class="detail-label">Excess</span><span class="detail-value">{{ money(policy.excess, policy.currency) }}</span></div>
                </div>
              </section>
            }
            <section class="card">
              <div class="card-header"><div><h2>What happens next</h2></div></div>
              <ol class="steps-list">
                <li><span class="step-num">1</span><div><strong>Claim validated</strong><p>We check your policy ownership, active cover and incident date.</p></div></li>
                <li><span class="step-num">2</span><div><strong>Officer review</strong><p>A Claims Officer picks up your claim, reviews evidence and sets a reserve.</p></div></li>
                <li><span class="step-num">3</span><div><strong>Decision & settlement</strong><p>You receive an approval or rejection decision, and approved claims are paid.</p></div></li>
              </ol>
            </section>
            <section class="callout callout-info">
              <div class="callout-icon"><mat-icon>upload_file</mat-icon></div>
              <div>
                <strong>Supporting documents</strong>
                <p>After submitting, upload photographs, police reports, quotations or invoices on the claim page.</p>
              </div>
            </section>
          </aside>
        </div>
      }
    </div>
  `,
})
export class CustomerClaimNewComponent {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  readonly loading = signal(true);
  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);
  readonly policies = signal<Policy[]>([]);
  readonly selectedPolicyId = signal('');
  readonly today = new Date().toISOString().slice(0, 10);

  readonly eligiblePolicies = computed(() => this.policies().filter((policy) => policy.isCurrentlyActive));
  readonly selectedPolicy = computed(() => this.eligiblePolicies().find((policy) => policy.id === this.selectedPolicyId()) ?? null);

  readonly formatDate = formatDate;
  readonly marketName = marketName;
  readonly money = money;
  readonly titleCase = titleCase;

  readonly form = this.fb.nonNullable.group({
    policyId: ['', [Validators.required]],
    claimType: ['MOTOR'],
    incidentDate: ['', [Validators.required]],
    claimedAmount: [0, [Validators.required, Validators.min(0.01)]],
    description: ['', [Validators.required, Validators.minLength(10), Validators.maxLength(4000)]],
  });

  async ngOnInit(): Promise<void> {
    await this.loadPolicies();
  }

  onPolicyChange(policyId: string): void {
    this.selectedPolicyId.set(policyId);
    const policy = this.eligiblePolicies().find((item) => item.id === policyId);
    if (policy) {
      this.form.controls.claimType.setValue(policy.policyType);
      const incidentDate = this.form.controls.incidentDate.value;
      if (incidentDate && (incidentDate < policy.startDate || incidentDate > policy.endDate || incidentDate > this.today)) {
        this.form.controls.incidentDate.setValue('');
      }
    }
  }

  async submit(): Promise<void> {
    if (this.submitting()) return;
    this.form.markAllAsTouched();
    this.error.set(null);
    const policy = this.selectedPolicy();
    if (this.form.invalid || !policy) {
      this.error.set('Please complete all required fields before submitting.');
      return;
    }

    const raw = this.form.getRawValue();
    const incidentDate = raw.incidentDate;
    if (incidentDate > this.today) {
      this.error.set('The incident date cannot be in the future.');
      return;
    }
    if (incidentDate < policy.startDate || incidentDate > policy.endDate) {
      this.error.set(`The incident date must fall within the policy coverage period (${formatDate(policy.startDate)} – ${formatDate(policy.endDate)}).`);
      return;
    }
    const claimedAmount = Number(raw.claimedAmount);
    if (claimedAmount > policy.coverageLimit) {
      this.error.set(`Claimed amount cannot exceed the coverage limit of ${money(policy.coverageLimit, policy.currency)}.`);
      return;
    }

    this.submitting.set(true);
    try {
      const claim = await firstValueFrom(
        this.api.submitClaim({
          policyId: policy.id,
          claimType: policy.policyType,
          incidentDate,
          description: raw.description.trim(),
          claimedAmount,
        })
      );
      await this.router.navigate(['/customer/claims', claim.id], { queryParams: { created: '1' } });
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.submitting.set(false);
    }
  }

  private async loadPolicies(): Promise<void> {
    this.loading.set(true);
    try {
      const policies = await firstValueFrom(this.api.getMyPolicies());
      this.policies.set(policies);
      const preselect = this.route.snapshot.queryParamMap.get('policyId');
      const eligible = policies.filter((policy) => policy.isCurrentlyActive);
      const chosen = eligible.find((policy) => policy.id === preselect) ?? eligible[0];
      if (chosen) {
        this.form.controls.policyId.setValue(chosen.id);
        this.onPolicyChange(chosen.id);
      }
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
