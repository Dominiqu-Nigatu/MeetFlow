import { Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../../core/services/auth';
import { apiMessage } from '../../../core/api';
import { Input } from '../../../shared/components/atoms/input/input';
import { Button } from '../../../shared/components/atoms/button/button';

@Component({
  selector: 'app-account',
  standalone: true,
  imports: [Input, Button],
  templateUrl: './account.html',
  styleUrl: './account.scss',
})
export class Account {
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  password = signal('');
  confirming = signal(false);
  deleting = signal(false);
  deletedAt = signal<string | null>(null);
  errorMessage = signal('');

  beginDeletion(): void {
    this.password.set('');
    this.errorMessage.set('');
    this.confirming.set(true);
  }

  cancelDeletion(): void {
    if (this.deleting()) return;
    this.confirming.set(false);
    this.errorMessage.set('');
  }

  async deleteAccount(): Promise<void> {
    if (this.deleting() || !this.confirming() || this.deletedAt()) return;
    if (!this.password()) {
      this.errorMessage.set('Enter your password to confirm.');
      return;
    }
    this.deleting.set(true);
    this.errorMessage.set('');
    try {
      await this.auth.deleteAccount(this.password());
      this.deletedAt.set(new Date().toISOString());
    } catch (e) {
      this.errorMessage.set(apiMessage(e, 'Could not delete the account. Nothing was changed.'));
      this.deleting.set(false);
      return;
    }
    await this.navigateToLogin();
  }

  async returnToLogin(): Promise<void> {
    if (!this.deletedAt() || this.deleting()) return;
    await this.navigateToLogin();
  }

  private async navigateToLogin(): Promise<void> {
    this.deleting.set(true);
    try {
      if (!(await this.router.navigate(['/login'], { state: { accountDeleted: true } }))) {
        this.errorMessage.set(
          'Account deleted, but sign in could not open. Please try again.',
        );
      }
    } catch {
      this.errorMessage.set(
        'Account deleted, but sign in could not open. Please try again.',
      );
    } finally {
      this.deleting.set(false);
    }
  }
}
