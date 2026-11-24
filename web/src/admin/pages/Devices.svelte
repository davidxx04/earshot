<script lang="ts">
  import { onMount } from 'svelte';
  import { language } from '../../lib/i18n';
  import { call, type Device } from '../api';
  import { t } from '../texts';

  let devices = $state<Device[] | null>(null);

  const date = (iso: string) => new Date(iso).toLocaleString(language, { dateStyle: 'medium', timeStyle: 'short' });

  async function load() {
    devices = await call<Device[]>('GET', '/devices');
  }

  async function revoke(id: string) {
    await call('DELETE', `/devices/${id}`);
    await load();
  }

  onMount(() => void load());
</script>

<div class="page">
  <h1>{t('devices')}</h1>
  {#if devices?.length === 0}
    <p class="muted">{t('noDevices')}</p>
  {/if}
  {#each devices ?? [] as device (device.id)}
    <section class="group" data-testid="device">
      <div>
        <h2>{device.name}</h2>
        <p class="muted">{t('pairedAt', date(device.pairedAt))}, {t('lastSeen', date(device.lastSeen))}</p>
      </div>
      <button class="danger" onclick={() => revoke(device.id)}>{t('revoke')}</button>
    </section>
  {/each}
</div>

<style>
  .group {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }

  .group button {
    background: var(--line);
  }
</style>
