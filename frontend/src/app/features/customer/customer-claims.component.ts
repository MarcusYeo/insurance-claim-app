import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  CLAIM_STATUSES,
  claimTypeLabel,
  formatDate,
  money,
  statusLabel,
  statusTone,
  timeAgo,
} from '../../core/format';
import { CustomerClaimSummary, PagedResult } from '../../core/models';

@Component({
  selector: 'app-customer-claims',
  imports: [RouterLink, MatButtonModule, MatIconModule, MatFormFieldModule, MatSelectModule, MatPaginatorModule],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Customer portal</div>
          <h1>My claims</h1>
          <p>Every claim you have submitted, with its latest status and decision.</p>
        </div>
        <div class="page-actions">
          <a mat-flat-button color="primary" routerLink="/customer/claims/new"><mat-icon>add</mat-icon>Submit a claim</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      <div class="filter-bar card">
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Status</mat-label>
          <mat-select [value]="status()" (selectionChange)="onStatusChange($event.value)">
            <mat-option value="">All statuses</mat-option>
            @for (item of statuses; track item) {
              <mat-option [value]="item">{{ statusLabel(item) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <div class="filter-summary">
          <strong>{{ result()?.totalCount ?? 0 }}</strong>
          <span>claim{{ (result()?.totalCount ?? 0) === 1 ? '' : 's' }} found</span>
        </div>
      </div>

      <section class="card">
        @if (loading()) {
          <div class="loading-state"><div class="spinner"></div><span>Loading your claims…</span></div>
        } @else if (!result() || result()!.items.length === 0) {
          <div class="empty-state">
            <div class="empty-icon"><mat-icon>receipt_long</mat-icon></div>
            <h3>No claims found</h3>
            <p>{{ status() ? 'No claims match this status filter.' : 'You have not submitted any claims yet.' }}</p>
            <a mat-flat-button color="primary" routerLink="/customer/claims/new">Submit a claim</a>
          </div>
        } @else {
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Claim</th>
                  <th>Type</th>
                  <th>Policy</th>
                  <th>Incident date</th>
                  <th class="text-right">Claimed</th>
                  <th>Status</th>
                  <th>Updated</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                @for (claim of result()!.items; track claim.id) {
                  <tr>
                    <td>
                      <a class="table-link" [routerLink]="['/customer/claims', claim.id]">{{ claim.claimNumber }}</a>
                      <div class="cell-sub">Submitted {{ formatDate(claim.createdAt) }}</div>
                    </td>
                    <td><span class="type-pill"><mat-icon>{{ claim.claimType === 'MOTOR' ? 'directions_car' : 'home_work' }}</mat-icon>{{ claimTypeLabel(claim.claimType) }}</span></td>
                    <td>{{ claim.policyNumber }}</td>
                    <td>{{ formatDate(claim.incidentDate) }}</td>
                    <td class="text-right"><strong>{{ money(claim.claimedAmount, claim.currency) }}</strong><div class="cell-sub">{{ money(claim.claimedAmountMyr, 'MYR') }}</div></td>
                    <td><span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span></td>
                    <td>{{ timeAgo(claim.updatedAt) }}</td>
                    <td class="text-right">
                      <a mat-stroked-button [routerLink]="['/customer/claims', claim.id]">View<mat-icon iconPositionEnd>chevron_right</mat-icon></a>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <mat-paginator
            [length]="result()!.totalCount"
            [pageSize]="pageSize"
            [pageIndex]="page() - 1"
            [pageSizeOptions]="[5, 10, 20]"
            (page)="onPage($event)"
            showFirstLastButtons
          />
        }
      </section>
    </div>
  `,
})
export class CustomerClaimsComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly status = signal('');
  readonly page = signal(1);
  pageSize = 10;
  readonly result = signal<PagedResult<CustomerClaimSummary> | null>(null);
  readonly statuses = CLAIM_STATUSES;

  readonly formatDate = formatDate;
  readonly timeAgo = timeAgo;
  readonly money = money;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly claimTypeLabel = claimTypeLabel;

  ngOnInit(): void {
    void this.load();
  }

  onStatusChange(value: string): void {
    this.status.set(value);
    this.page.set(1);
    void this.load();
  }

  onPage(event: PageEvent): void {
    this.pageSize = event.pageSize;
    this.page.set(event.pageIndex + 1);
    void this.load(event.pageSize);
  }

  private async load(pageSize = this.pageSize): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.result.set(
        await firstValueFrom(
          this.api.getMyClaims({ status: this.status(), page: this.page(), pageSize })
        )
      );
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
