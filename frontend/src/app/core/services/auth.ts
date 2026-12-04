import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { API_URL } from '../api';
import { WorkspaceStore } from './workspace-store';

export interface AuthUser {
  id: number;
  email: string;
  name: string;
}
interface AuthResponse {
  token: string;
  user: AuthUser;
}
const KEY = 'meetflow.session';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly store = inject(WorkspaceStore);
  private readonly session = signal<AuthResponse | null>(this.read());
  readonly user = () => this.session()?.user ?? null;

  get token(): string | null {
    return this.session()?.token ?? null;
  }
  get isLoggedIn(): boolean {
    return !!this.token;
  }

  async login(email: string, password: string) {
    this.set(await firstValueFrom(this.http.post<AuthResponse>(`${API_URL}/auth/login`, { email, password })));
  }
  async register(name: string, email: string, password: string) {
    this.set(
      await firstValueFrom(this.http.post<AuthResponse>(`${API_URL}/auth/register`, { name, email, password })),
    );
  }
  async deleteAccount(password: string) {
    await firstValueFrom(this.http.delete(`${API_URL}/account`, { body: { password } }));
    this.clear();
  }
  async logout() {
    this.clear();
    await this.router.navigate(['/login']);
  }
  expire() {
    this.clear();
    void this.router.navigate(['/login']);
  }

  private set(s: AuthResponse) {
    this.store.reset();
    sessionStorage.setItem(KEY, JSON.stringify(s));
    this.session.set(s);
  }
  private clear() {
    sessionStorage.removeItem(KEY);
    this.session.set(null);
    this.store.reset();
  }
  private read(): AuthResponse | null {
    try {
      return JSON.parse(sessionStorage.getItem(KEY) ?? 'null');
    } catch {
      return null;
    }
  }
}
