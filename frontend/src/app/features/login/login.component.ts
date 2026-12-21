import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { DEMO_ACCOUNTS } from '../../core/api.config';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { apiErrorMessage } from '../../core/format';

type DemoAccount = (typeof DEMO_ACCOUNTS)[number];

@Component({
  selector: 'app-login',
  imports: [
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  template: `
    <div class="login-page">
      <section class="login-brand">
        <div class="login-brand-top">
          <div class="brand-mark"><span></span></div>
          <div>
            <div class="brand-name">CHUBB</div>
            <div class="brand-sub">APAC Claims</div>
          </div>
        </div>

        <div class="login-hero">
          <div class="eyebrow light">Claims management platform</div>
          <h1>One claims journey.<br />Six APAC markets.</h1>
          <p>
            From first notice of loss to settlement — motor and property claims in one secure,
            role-based workspace.
          </p>

          <div class="login-feature-list">
            <div class="login-feature">
              <div class="login-feature-icon"><mat-icon>verified_user</mat-icon></div>
              <div>
                <strong>Role-based by design</strong>
                <span>Customers, officers and managers each get a focused portal.</span>
              </div>
            </div>
            <div class="login-feature">
              <div class="login-feature-icon"><mat-icon>bolt</mat-icon></div>
              <div>
                <strong>End-to-end claim lifecycle</strong>
                <span>Submission, assessment, approval, payment and settlement.</span>
              </div>
            </div>
            <div class="login-feature">
              <div class="login-feature-icon"><mat-icon>account_balance</mat-icon></div>
              <div>
                <strong>Live liability exposure</strong>
                <span>Asynchronous exposure projections reserved for Claims Managers.</span>
              </div>
            </div>
          </div>
        </div>

        <div class="login-brand-footer">
          Reporting currency: MYR · Markets: Malaysia, Singapore, Indonesia, Thailand, Philippines, Vietnam
        </div>
      </section>

      <section class="login-panel">
        <div class="login-card">
          <div class="login-card-head">
            <h2>Sign in</h2>
            <p>Use your Chubb APAC claims account to continue.</p>
          </div>

          <form [formGroup]="form" (ngSubmit)="submit()">
            <mat-form-field appearance="outline" class="full-width">
              <mat-label>Email address</mat-label>
              <mat-icon matPrefix>mail</mat-icon>
              <input matInput formControlName="email" type="email" autocomplete="username" placeholder="name@example.com" />
              @if (form.controls.email.touched && form.controls.email.invalid) {
                <mat-error>Enter a valid email address.</mat-error>
              }
            </mat-form-field>

            <mat-form-field appearance="outline" class="full-width">
              <mat-label>Password</mat-label>
              <mat-icon matPrefix>lock</mat-icon>
              <input
                matInput
                formControlName="password"
                [type]="showPassword() ? 'text' : 'password'"
                autocomplete="current-password"
                placeholder="Enter your password"
              />
              <button mat-icon-button matSuffix type="button" (click)="showPassword.set(!showPassword())" [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'">
                <mat-icon>{{ showPassword() ? 'visibility_off' : 'visibility' }}</mat-icon>
              </button>
              @if (form.controls.password.touched && form.controls.password.invalid) {
                <mat-error>Password is required.</mat-error>
              }
            </mat-form-field>

            @if (error()) {
              <div class="form-error" role="alert">
                <mat-icon>error_outline</mat-icon>
                <span>{{ error() }}</span>
              </div>
            }

            <button mat-flat-button color="primary" type="submit" class="submit-button" [disabled]="loading()">
              <span>{{ loading() ? 'Signing in…' : 'Sign in' }}</span>
              @if (loading()) {
                <mat-spinner diameter="18"></mat-spinner>
              } @else {
                <mat-icon>arrow_forward</mat-icon>
              }
            </button>
          </form>

          <div class="demo-divider"><span>Demo accounts — click to sign in</span></div>

          <div class="demo-accounts">
            @for (account of demoAccounts; track account.email) {
              <button type="button" class="demo-account" [disabled]="loading()" (click)="useDemo(account)">
                <div class="demo-account-icon"><mat-icon>{{ account.icon }}</mat-icon></div>
                <div class="demo-account-text">
                  <strong>{{ account.label }} · {{ account.name }}</strong>
                  <span>{{ account.description }}</span>
                  <code>{{ account.email }} / {{ account.password }}</code>
                </div>
                <mat-icon class="demo-arrow">north_east</mat-icon>
              </button>
            }
          </div>
        </div>
      </section>
    </div>
  `,
})
export class LoginComponent {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  readonly demoAccounts = DEMO_ACCOUNTS;
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly showPassword = signal(false);

  readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required]],
  });

  useDemo(account: DemoAccount): void {
    this.form.setValue({ email: account.email, password: account.password });
    this.submit();
  }

  async submit(): Promise<void> {
    if (this.loading()) return;
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    this.loading.set(true);
    this.error.set(null);
    try {
      const response = await firstValueFrom(this.api.login(this.form.controls.email.value.trim(), this.form.controls.password.value));
      this.auth.setSession(response);
      await this.router.navigateByUrl(this.auth.homeFor(response.user.role));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
