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
  confirmation = signal('');
  submitted = signal(false);
  touched = signal(false);
  deleting = signal(false);
  deletedAt = signal<string | null>(null);
  errorMessage = signal('');

  confirmationError(): string {
    return (this.submitted() || this.touched()) && this.confirmation() !== 'DELETE'
      ? 'Type DELETE exactly to confirm.'
      : '';
  }

  beginDeletion(): void {
    this.confirmation.set('');
    this.password.set('');
    this.submitted.set(false);
    this.touched.set(false);
    this.errorMessage.set('');
    this.confirming.set(true);
  }

  cancelDeletion(): void {
    if (this.deleting()) return;
    this.confirming.set(false);
    this.confirmation.set('');
    this.submitted.set(false);
    this.touched.set(false);
    this.errorMessage.set('');
  }

  async deleteAccount(): Promise<void> {
    if (this.deleting() || !this.confirming() || this.deletedAt()) return;
    this.submitted.set(true);
    if (this.confirmationError()) return;
    if (!this.password()) {
      this.errorMessage.set('Enter your password to confirm.');
      return;
    }
    this.deleting.set(true);
    this.errorMessage.set('');
    try {
      await this.auth.deleteAccount(this.password()); // server soft-deletes and we are signed out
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
