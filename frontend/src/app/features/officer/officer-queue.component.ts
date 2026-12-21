import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  formatDate,
  MARKETS,
  money,
  myr,
  priorityTone,
  timeAgo,
  titleCase,
} from '../../core/format';
import { ClaimSummary, PagedResult } from '../../core/models';

@Component({
  selector: 'app-officer-queue',
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
  ],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims officer portal</div>
          <h1>Incoming claims queue</h1>
          <p>Unassigned new claims waiting to be picked up. Oldest submissions appear first.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/officer/assigned"><mat-icon>assignment</mat-icon>My assigned claims</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }
      @if (success()) {
        <div class="alert alert-success"><mat-icon>check_circle</mat-icon><span>{{ success() }}</span></div>
      }

      <form [formGroup]="filterForm" (ngSubmit)="applyFilters()" class="filter-bar card">
        <mat-form-field appearance="outline" class="filter-field grow">
          <mat-label>Search</mat-label>
          <mat-icon matPrefix>search</mat-icon>
          <input matInput formControlName="search" placeholder="Claim, customer, policy…" />
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Claim type</mat-label>
          <mat-select formControlName="claimType">
            <mat-option value="">All types</mat-option>
            <mat-option value="MOTOR">Motor</mat-option>
            <mat-option value="PROPERTY">Property</mat-option>
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Priority</mat-label>
          <mat-select formControlName="priority">
            <mat-option value="">All priorities</mat-option>
            @for (item of priorities; track item) {
              <mat-option [value]="item">{{ titleCase(item) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Market</mat-label>
          <mat-select formControlName="market">
            <mat-option value="">All markets</mat-option>
            @for (market of markets; track market.code) {
              <mat-option [value]="market.code">{{ market.code }} · {{ market.name }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field date-field">
          <mat-label>Submitted from</mat-label>
          <input matInput type="date" formControlName="dateFrom" />
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field date-field">
          <mat-label>Submitted to</mat-label>
          <input matInput type="date" formControlName="dateTo" />
        </mat-form-field>
        <div class="filter-actions">
          <button mat-flat-button color="primary" type="submit"><mat-icon>filter_alt</mat-icon>Apply</button>
          <button mat-stroked-button type="button" (click)="resetFilters()">Reset</button>
        </div>
      </form>

      <section class="card">
        <div class="card-header">
          <div><h2>Unassigned · New</h2><p>{{ result()?.totalCount ?? 0 }} claim{{ (result()?.totalCount ?? 0) === 1 ? '' : 's' }} in the queue</p></div>
        </div>
        @if (loading()) {
          <div class="loading-state"><div class="spinner"></div><span>Loading incoming claims…</span></div>
        } @else if (!result() || result()!.items.length === 0) {
          <div class="empty-state">
            <div class="empty-icon"><mat-icon>inbox</mat-icon></div>
            <h3>The queue is clear</h3>
            <p>No unassigned new claims match the current filters.</p>
          </div>
        } @else {
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Claim</th>
                  <th>Customer</th>
                  <th>Market</th>
                  <th>Type</th>
                  <th class="text-right">Claimed amount</th>
                  <th>Priority</th>
                  <th>Submitted</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                @for (claim of result()!.items; track claim.id) {
                  <tr>
                    <td>
                      <a class="table-link" [routerLink]="['/officer/claims', claim.id]">{{ claim.claimNumber }}</a>
                      <div class="cell-sub">{{ claim.policyNumber }}</div>
                    </td>
                    <td>{{ claim.customerName }}</td>
                    <td><span class="market-badge">{{ claim.market }}</span></td>
                    <td><span class="type-pill"><mat-icon>{{ claim.claimType === 'MOTOR' ? 'directions_car' : 'home_work' }}</mat-icon>{{ claimTypeLabel(claim.claimType) }}</span></td>
                    <td class="text-right"><strong>{{ money(claim.claimedAmount, claim.currency) }}</strong><div class="cell-sub">{{ myr(claim.claimedAmountMyr) }}</div></td>
                    <td><span [class]="'chip chip-' + priorityTone(claim.priority)">{{ titleCase(claim.priority) }}</span></td>
                    <td>{{ timeAgo(claim.createdAt) }}<div class="cell-sub">{{ formatDate(claim.createdAt) }}</div></td>
                    <td class="text-right">
                      <div class="row-actions">
                        <a mat-stroked-button [routerLink]="['/officer/claims', claim.id]">Review</a>
                        <button mat-flat-button color="primary" type="button" [disabled]="busyId() === claim.id" (click)="pickup(claim)">
                          @if (busyId() === claim.id) { <mat-spinner diameter="16"></mat-spinner> } @else { <mat-icon>pan_tool_alt</mat-icon> }
                          Pick up
                        </button>
                      </div>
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
export class OfficerQueueComponent {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly fb = inject(FormBuilder);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly busyId = signal<string | null>(null);
  readonly page = signal(1);
  pageSize = 10;
  readonly result = signal<PagedResult<ClaimSummary> | null>(null);
  readonly priorities = ['CRITICAL', 'HIGH', 'MEDIUM', 'LOW'];
  readonly markets = MARKETS;

  readonly filterForm = this.fb.nonNullable.group({
    search: [''],
    claimType: [''],
    priority: [''],
    market: [''],
    dateFrom: [''],
    dateTo: [''],
  });

  readonly claimTypeLabel = claimTypeLabel;
  readonly formatDate = formatDate;
  readonly money = money;
  readonly myr = myr;
  readonly priorityTone = priorityTone;
  readonly timeAgo = timeAgo;
  readonly titleCase = titleCase;

  ngOnInit(): void {
    void this.load();
  }

  applyFilters(): void {
    this.page.set(1);
    void this.load();
  }

  resetFilters(): void {
    this.filterForm.reset({ search: '', claimType: '', priority: '', market: '', dateFrom: '', dateTo: '' });
    this.page.set(1);
    void this.load();
  }

  onPage(event: PageEvent): void {
    this.pageSize = event.pageSize;
    this.page.set(event.pageIndex + 1);
    void this.load();
  }

  async pickup(claim: ClaimSummary): Promise<void> {
    if (this.busyId()) return;
    this.busyId.set(claim.id);
    this.error.set(null);
    this.success.set(null);
    try {
      await firstValueFrom(this.api.pickupClaim(claim.id));
      await this.router.navigate(['/officer/claims', claim.id]);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
      await this.load();
    } finally {
      this.busyId.set(null);
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.result.set(await firstValueFrom(this.api.getQueue({ ...this.filterForm.getRawValue(), page: this.page(), pageSize: this.pageSize })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
