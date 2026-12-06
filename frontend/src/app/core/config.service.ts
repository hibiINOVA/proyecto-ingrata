import { Injectable } from '@angular/core';
import { environment } from '../../environments/environment';

@Injectable({ providedIn: 'root' })
export class ConfigService {
  private readonly fallback = environment.apiUrl;
  private _apiUrl = this.fallback;

  get apiUrl(): string {
    return this._apiUrl;
  }

  async load(): Promise<void> {
    if (!environment.production) {
      return;
    }
    try {
      const res = await fetch('https://raw.githubusercontent.com/hibiINOVA/proyecto-ingrata/main/url.txt?t=' + Date.now(), { cache: 'no-store' });
      if (res.ok) {
        const url = (await res.text()).trim();
        if (url) {
          this._apiUrl = url;
        }
      }
    } catch {
      // mantener fallback
    }
  }
}
