(() => {
  'use strict';

  const state = {
    config: {
      name: 'Sabor Urbano',
      tagline: 'Sándwiches, Salchipapas y Bebidas Heladas',
      currencySymbol: 'S/',
      address: '',
      phone: '',
    },
    categorias: [],
    productos: [],
    pedidos: [],
    stats: null,
    activeView: 'pos',
    posCategoryId: null,
    posSearch: '',
    posOnlyAvailable: true,
    orderStatusFilter: 'Activos',
    orderTipoFilter: '',
    orderSearch: '',
    adminCategoryId: null,
    adminSearch: '',
    tipoAtencion: 'Mesa',
    cart: [], // { productoId, nombre, precio, icono, cantidad, notasItem }
  };

  const ESTADOS_ORDEN = ['Pendiente', 'En preparación', 'Listo', 'Entregado', 'Cancelado'];

  const $ = (sel) => document.querySelector(sel);
  const $$ = (sel) => Array.from(document.querySelectorAll(sel));

  function esc(str) {
    return String(str ?? '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function money(val) {
    const num = Number(val || 0);
    return `${state.config.currencySymbol} ${num.toFixed(2)}`;
  }

  function hexToRgba(hex, alpha = 0.14) {
    const clean = (hex || '#D9532F').replace('#', '');
    if (clean.length !== 6) return `rgba(217,83,47,${alpha})`;
    const r = parseInt(clean.slice(0, 2), 16);
    const g = parseInt(clean.slice(2, 4), 16);
    const b = parseInt(clean.slice(4, 6), 16);
    return `rgba(${r}, ${g}, ${b}, ${alpha})`;
  }

  function estadoSlug(estado) {
    return String(estado || '').toLowerCase().replace(/\s+/g, '-');
  }

  function formatFecha(iso) {
    if (!iso) return '';
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return iso;
    return d.toLocaleString('es-PE', {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  }

  function showToast(msg, type = 'info') {
    const container = $('#toastContainer');
    const el = document.createElement('div');
    el.className = `toast ${type}`;
    el.textContent = msg;
    container.appendChild(el);
    setTimeout(() => {
      el.style.opacity = '0';
      el.style.transform = 'translateY(8px)';
      setTimeout(() => el.remove(), 220);
    }, 3400);
  }

  async function api(url, options = {}) {
    const res = await fetch(url, {
      headers: { 'Content-Type': 'application/json', ...(options.headers || {}) },
      ...options,
    });

    if (res.status === 204) return null;

    let body = null;
    try {
      body = await res.json();
    } catch {
      body = null;
    }

    if (!res.ok) {
      const msg = body?.error || body?.title || `Error HTTP ${res.status}`;
      const err = new Error(msg);
      err.status = res.status;
      err.body = body;
      throw err;
    }
    return body;
  }

  // ==================== INICIALIZACIÓN ====================
  async function init() {
    bindEvents();
    await loadConfig();
    await Promise.all([loadCategorias(), loadProductos(), loadPedidos()]);
    renderAll();
  }

  async function loadConfig() {
    try {
      state.config = await api('/api/config');
      $('#brandName').textContent = state.config.name;
      $('#brandTagline').textContent = state.config.tagline;
      document.title = `${state.config.name} — Gestor de Pedidos`;
      $$('.currency-lbl').forEach((el) => { el.textContent = state.config.currencySymbol; });
    } catch (e) {
      console.warn('No se pudo cargar config:', e);
    }
  }

  async function loadCategorias() {
    try {
      state.categorias = await api('/api/categorias');
      if (state.categorias.length > 0 && !state.categorias.some((c) => c.id === state.posCategoryId)) {
        state.posCategoryId = state.categorias[0].id;
      }
    } catch (e) {
      showToast(`No se pudieron cargar categorías: ${e.message}`, 'error');
    }
  }

  async function loadProductos() {
    try {
      state.productos = await api('/api/productos');
    } catch (e) {
      showToast(`No se pudieron cargar productos: ${e.message}`, 'error');
    }
  }

  async function loadPedidos() {
    try {
      state.pedidos = await api('/api/pedidos');
      updatePendingBadge();
    } catch (e) {
      showToast(`No se pudieron cargar pedidos: ${e.message}`, 'error');
    }
  }

  async function loadStats() {
    try {
      state.stats = await api('/api/estadisticas');
    } catch (e) {
      showToast(`No se pudieron cargar estadísticas: ${e.message}`, 'error');
    }
  }

  function updatePendingBadge() {
    const activos = state.pedidos.filter((p) =>
      p.estado === 'Pendiente' || p.estado === 'En preparación' || p.estado === 'Listo'
    ).length;
    const badge = $('#badgePendientes');
    badge.textContent = activos;
    badge.classList.toggle('hidden', activos === 0);
  }

  // ==================== NAVEGACIÓN ====================
  function switchView(viewName) {
    state.activeView = viewName;
    $$('.nav-tab').forEach((btn) => btn.classList.toggle('active', btn.dataset.view === viewName));
    $$('.view').forEach((sec) => sec.classList.toggle('active', sec.id === `view-${viewName}`));

    if (viewName === 'pos') {
      renderPosCategories();
      renderPosMenu();
    } else if (viewName === 'pedidos') {
      loadPedidos().then(renderOrders);
    } else if (viewName === 'menu') {
      renderAdminCategories();
      renderAdminProducts();
    } else if (viewName === 'resumen') {
      loadStats().then(renderDashboard);
    }
  }

  function renderAll() {
    renderPosCategories();
    renderPosMenu();
    renderCart();
    renderOrders();
    renderAdminCategories();
    renderAdminProducts();
    if (state.activeView === 'resumen') renderDashboard();
  }

  // ==================== POS: CATEGORÍAS Y MENÚ ====================
  function getFilteredPosProducts() {
    const q = state.posSearch.trim().toLowerCase();
    return state.productos.filter((p) => {
      if (state.posOnlyAvailable && !p.disponible) return false;
      if (state.posCategoryId !== null && p.categoriaId !== state.posCategoryId) return false;
      if (q) {
        const hay = `${p.nombre} ${p.descripcion} ${p.categoriaNombre}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }

  function renderPosCategories() {
    const container = $('#posCategoryTabs');
    if (state.categorias.length === 0) {
      container.innerHTML = '';
      return;
    }

    if (!state.categorias.some((c) => c.id === state.posCategoryId)) {
      state.posCategoryId = state.categorias[0].id;
    }

    let html = '';
    for (const c of state.categorias) {
      const cnt = state.productos.filter((p) =>
        p.categoriaId === c.id && (!state.posOnlyAvailable || p.disponible)
      ).length;
      html += `
        <button type="button" class="cat-pill ${state.posCategoryId === c.id ? 'active' : ''}" data-cat="${c.id}">
          <span>${esc(c.icono)} ${esc(c.nombre)}</span>
          <span class="count">${cnt}</span>
        </button>
      `;
    }

    container.innerHTML = html;
    container.querySelectorAll('.cat-pill').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.posCategoryId = Number(btn.dataset.cat);
        renderPosCategories();
        renderPosMenu();
      });
    });
  }

  function renderPosMenu() {
    const container = $('#posMenuContainer');
    const filtered = getFilteredPosProducts();

    if (filtered.length === 0) {
      const q = state.posSearch.trim().toLowerCase();
      let otherMatchesHtml = '';
      if (q) {
        const otherCats = state.categorias.filter((c) =>
          c.id !== state.posCategoryId &&
          state.productos.some((p) =>
            p.categoriaId === c.id &&
            (!state.posOnlyAvailable || p.disponible) &&
            `${p.nombre} ${p.descripcion} ${p.categoriaNombre}`.toLowerCase().includes(q)
          )
        );
        if (otherCats.length > 0) {
          otherMatchesHtml = `
            <p style="margin-top:8px;">Encontramos coincidencias en otras secciones:</p>
            <div class="jump-cats">
              ${otherCats.map((c) => `<button type="button" class="btn-secondary btn-sm" data-jumpcat="${c.id}">${esc(c.icono)} ${esc(c.nombre)}</button>`).join('')}
            </div>
          `;
        }
      }
      container.innerHTML = `
        <div class="empty-state">
          <div class="ico">🔎</div>
          <h3>No se encontraron productos en esta sección</h3>
          <p>Prueba otra palabra de búsqueda o elige otra categoría del menú.</p>
          ${otherMatchesHtml}
        </div>
      `;
      container.querySelectorAll('[data-jumpcat]').forEach((btn) => {
        btn.addEventListener('click', () => {
          state.posCategoryId = Number(btn.dataset.jumpcat);
          renderPosCategories();
          renderPosMenu();
        });
      });
      return;
    }

    const groups = new Map();
    for (const c of state.categorias) {
      const prods = filtered.filter((p) => p.categoriaId === c.id);
      if (prods.length > 0) groups.set(c, prods);
    }

    let html = '';
    for (const [cat, prods] of groups.entries()) {
      const tint = hexToRgba(cat.colorHex, 0.14);
      html += `
        <div class="menu-group">
          <div class="menu-group-header">
            <div class="menu-group-title">
              <div class="menu-group-badge" style="background:${tint};">${esc(cat.icono)}</div>
              <div>
                <h3>${esc(cat.nombre)}</h3>
                <p>${esc(cat.descripcion)}</p>
              </div>
            </div>
            <span class="menu-group-count">${prods.length} ${prods.length === 1 ? 'opción' : 'opciones'}</span>
          </div>
          <div class="products-grid">
      `;

      for (const p of prods) {
        const inCart = state.cart.find((i) => i.productoId === p.id);
        const qty = inCart ? inCart.cantidad : 0;
        html += `
          <article class="product-card ${qty > 0 ? 'in-cart' : ''} ${!p.disponible ? 'unavailable' : ''}">
            <div>
              <div class="prod-top">
                <div class="prod-icon" style="background:${tint};">${esc(p.icono)}</div>
                <div class="prod-badges">
                  ${p.destacado ? '<span class="mini-badge">⭐ Popular</span>' : ''}
                  ${!p.disponible ? '<span class="mini-badge soldout">Agotado</span>' : `<span class="mini-badge time">⏱ ${p.tiempoPrepMin} min</span>`}
                </div>
              </div>
              <h4 class="prod-title">${esc(p.nombre)}</h4>
              <p class="prod-desc">${esc(p.descripcion || 'Preparado al momento.')}</p>
            </div>
            <div class="prod-footer">
              <span class="prod-price">${money(p.precio)}</span>
              ${
                !p.disponible
                  ? `<button type="button" class="btn-add" disabled>Agotado</button>`
                  : qty > 0
                    ? `<div class="qty-stepper">
                         <button type="button" data-dec="${p.id}" aria-label="Quitar uno">−</button>
                         <span>${qty}</span>
                         <button type="button" data-inc="${p.id}" aria-label="Agregar uno">+</button>
                       </div>`
                    : `<button type="button" class="btn-add" data-add="${p.id}">+ Agregar</button>`
              }
            </div>
          </article>
        `;
      }

      html += `</div></div>`;
    }

    container.innerHTML = html;

    container.querySelectorAll('[data-add]').forEach((btn) => {
      btn.addEventListener('click', () => addToCart(Number(btn.dataset.add)));
    });
    container.querySelectorAll('[data-inc]').forEach((btn) => {
      btn.addEventListener('click', () => changeCartQty(Number(btn.dataset.inc), 1));
    });
    container.querySelectorAll('[data-dec]').forEach((btn) => {
      btn.addEventListener('click', () => changeCartQty(Number(btn.dataset.dec), -1));
    });
  }

  // ==================== CARRITO / COMANDA ====================
  function addToCart(productoId) {
    const prod = state.productos.find((p) => p.id === productoId);
    if (!prod || !prod.disponible) return;

    const existing = state.cart.find((i) => i.productoId === productoId);
    if (existing) {
      existing.cantidad += 1;
    } else {
      state.cart.push({
        productoId: prod.id,
        nombre: prod.nombre,
        precio: Number(prod.precio),
        icono: prod.icono,
        cantidad: 1,
        notasItem: '',
      });
    }
    renderCart();
    renderPosMenu();
  }

  function changeCartQty(productoId, delta) {
    const idx = state.cart.findIndex((i) => i.productoId === productoId);
    if (idx === -1) return;
    state.cart[idx].cantidad += delta;
    if (state.cart[idx].cantidad <= 0) {
      state.cart.splice(idx, 1);
    }
    renderCart();
    renderPosMenu();
  }

  function removeFromCart(productoId) {
    state.cart = state.cart.filter((i) => i.productoId !== productoId);
    renderCart();
    renderPosMenu();
  }

  function clearCart() {
    state.cart = [];
    $('#descuento').value = '0';
    $('#montoRecibido').value = '';
    $('#pedidoNotas').value = '';
    renderCart();
    renderPosMenu();
  }

  function renderCart() {
    const container = $('#cartItems');
    const totalUnits = state.cart.reduce((s, i) => s + i.cantidad, 0);
    $('#mobileCartCount').textContent = totalUnits;
    $('#cartSummaryLine').textContent = totalUnits === 0
      ? 'Sin productos aún'
      : `${totalUnits} ${totalUnits === 1 ? 'unidad' : 'unidades'} en comanda`;

    if (state.cart.length === 0) {
      container.innerHTML = `
        <div class="empty-cart">
          <div class="empty-ico">🥪</div>
          <p><strong>Tu comanda está vacía</strong></p>
          <span>Selecciona productos del menú ordenado por categoría para armar el pedido.</span>
        </div>
      `;
    } else {
      container.innerHTML = state.cart.map((item) => `
        <div class="cart-item">
          <div class="cart-item-top">
            <div>
              <div class="cart-item-name">${esc(item.icono)} ${esc(item.nombre)}</div>
              <div class="cart-item-unit">${money(item.precio)} c/u</div>
            </div>
            <button type="button" class="cart-item-remove" data-rm="${item.productoId}" title="Quitar">✕</button>
          </div>
          <div class="cart-item-controls">
            <div class="qty-stepper">
              <button type="button" data-cdec="${item.productoId}">−</button>
              <span>${item.cantidad}</span>
              <button type="button" data-cinc="${item.productoId}">+</button>
            </div>
            <span class="cart-item-sub">${money(item.precio * item.cantidad)}</span>
          </div>
          <input
            type="text"
            class="cart-item-note"
            data-note="${item.productoId}"
            placeholder="Nota (ej. sin cebolla, bien helada, todas las cremas)"
            value="${esc(item.notasItem)}"
            maxlength="240"
          />
        </div>
      `).join('');

      container.querySelectorAll('[data-rm]').forEach((b) =>
        b.addEventListener('click', () => removeFromCart(Number(b.dataset.rm)))
      );
      container.querySelectorAll('[data-cinc]').forEach((b) =>
        b.addEventListener('click', () => changeCartQty(Number(b.dataset.cinc), 1))
      );
      container.querySelectorAll('[data-cdec]').forEach((b) =>
        b.addEventListener('click', () => changeCartQty(Number(b.dataset.cdec), -1))
      );
      container.querySelectorAll('[data-note]').forEach((inp) =>
        inp.addEventListener('input', () => {
          const item = state.cart.find((i) => i.productoId === Number(inp.dataset.note));
          if (item) item.notasItem = inp.value;
        })
      );
    }

    updateCartTotals();
  }

  function getCartTotals() {
    const subtotal = state.cart.reduce((s, i) => s + i.precio * i.cantidad, 0);
    const rawDesc = Math.max(0, Number($('#descuento').value || 0));
    const discount = Math.min(rawDesc, subtotal);
    const total = Math.max(0, Math.round((subtotal - discount) * 100) / 100);
    return { subtotal, discount, total };
  }

  function updateCartTotals() {
    const { subtotal, discount, total } = getCartTotals();

    $('#cartSubtotal').textContent = money(subtotal);
    $('#cartDiscount').textContent = `- ${money(discount)}`;
    $('#cartDiscountRow').classList.toggle('hidden', discount <= 0);
    $('#cartTotal').textContent = money(total);
    updateCashBox(total);
  }

  function updateCashBox(totalParam) {
    const total = totalParam !== undefined ? totalParam : getCartTotals().total;
    const isCash = $('#metodoPago').value === 'Efectivo';
    const box = $('#efectivoBox');
    box.classList.toggle('hidden', !isCash);
    if (!isCash) return;

    // Botones rápidos de monto (Exacto + billetes útiles)
    const quick = $('#cashQuickBtns');
    const bills = [10, 20, 50, 100, 200].filter((b) => b >= total);
    let qHtml = `<button type="button" class="cash-chip" data-cash="${total.toFixed(2)}">Exacto</button>`;
    for (const b of bills) {
      if (Math.abs(b - total) > 0.009) {
        qHtml += `<button type="button" class="cash-chip" data-cash="${b.toFixed(2)}">${money(b).replace('.00', '')}</button>`;
      }
    }
    quick.innerHTML = qHtml;
    quick.querySelectorAll('[data-cash]').forEach((btn) => {
      btn.addEventListener('click', () => {
        $('#montoRecibido').value = Number(btn.dataset.cash).toFixed(2);
        updateCashBox();
      });
    });

    // Cálculo de vuelto en vivo
    const rawVal = $('#montoRecibido').value.trim();
    const row = $('#vueltoRow');
    const lbl = $('#vueltoLabel');
    const disp = $('#vueltoDisplay');

    if (total <= 0) {
      row.className = 'vuelto-row neutral';
      lbl.textContent = 'Vuelto a devolver';
      disp.textContent = money(0);
      return;
    }

    if (rawVal === '') {
      row.className = 'vuelto-row neutral';
      lbl.textContent = 'Ingresa el efectivo recibido';
      disp.textContent = money(0);
      return;
    }

    const recibido = Math.round(Number(rawVal) * 100) / 100;
    const diff = Math.round((recibido - total) * 100) / 100;

    if (Number.isNaN(recibido) || recibido < 0) {
      row.className = 'vuelto-row short';
      lbl.textContent = 'Monto inválido';
      disp.textContent = '—';
    } else if (diff < 0) {
      row.className = 'vuelto-row short';
      lbl.textContent = 'Falta por pagar';
      disp.textContent = money(Math.abs(diff));
    } else if (diff === 0) {
      row.className = 'vuelto-row exact';
      lbl.textContent = 'Pago exacto (sin vuelto)';
      disp.textContent = money(0);
    } else {
      row.className = 'vuelto-row ok';
      lbl.textContent = 'Vuelto a devolver';
      disp.textContent = money(diff);
    }
  }

  async function submitOrder(ev) {
    ev.preventDefault();
    if (state.cart.length === 0) {
      showToast('Agrega al menos un producto al pedido.', 'error');
      return;
    }

    const clienteNombre = $('#clienteNombre').value.trim();
    const numeroMesa = $('#numeroMesa').value.trim();
    const direccionEntrega = $('#direccionEntrega').value.trim();
    const metodoPago = $('#metodoPago').value;
    const { total } = getCartTotals();

    if (!clienteNombre) {
      showToast('Ingresa el nombre del cliente.', 'error');
      $('#clienteNombre').focus();
      return;
    }
    if (state.tipoAtencion === 'Mesa' && !numeroMesa) {
      showToast('Indica el número de mesa.', 'error');
      $('#numeroMesa').focus();
      return;
    }
    if (state.tipoAtencion === 'Delivery' && !direccionEntrega) {
      showToast('Indica la dirección de entrega.', 'error');
      $('#direccionEntrega').focus();
      return;
    }

    let montoRecibido = null;
    if (metodoPago === 'Efectivo') {
      const rawCash = $('#montoRecibido').value.trim();
      if (rawCash === '') {
        showToast('Indica con cuánto efectivo paga el cliente.', 'error');
        $('#montoRecibido').focus();
        return;
      }
      montoRecibido = Math.round(Number(rawCash) * 100) / 100;
      if (Number.isNaN(montoRecibido) || montoRecibido < total) {
        showToast(`El efectivo ingresado es menor al total (${money(total)}).`, 'error');
        $('#montoRecibido').focus();
        return;
      }
    }

    const payload = {
      clienteNombre,
      tipoAtencion: state.tipoAtencion,
      numeroMesa: state.tipoAtencion === 'Mesa' ? numeroMesa : null,
      direccionEntrega: state.tipoAtencion === 'Delivery' ? direccionEntrega : null,
      telefono: $('#telefono').value.trim() || null,
      notas: $('#pedidoNotas').value.trim() || null,
      metodoPago,
      descuento: Math.max(0, Number($('#descuento').value || 0)),
      montoRecibido,
      items: state.cart.map((i) => ({
        productoId: i.productoId,
        cantidad: i.cantidad,
        notasItem: i.notasItem.trim() || null,
      })),
    };

    const btn = $('#submitOrderBtn');
    btn.disabled = true;
    btn.textContent = 'Registrando pedido...';

    try {
      const pedido = await api('/api/pedidos', {
        method: 'POST',
        body: JSON.stringify(payload),
      });

      showToast(`Pedido ${pedido.codigoPedido} registrado correctamente`, 'success');
      state.pedidos.unshift(pedido);
      updatePendingBadge();

      // Limpiar formulario y carrito
      state.cart = [];
      $('#clienteNombre').value = '';
      $('#telefono').value = '';
      $('#numeroMesa').value = '';
      $('#direccionEntrega').value = '';
      $('#pedidoNotas').value = '';
      $('#descuento').value = '0';
      $('#montoRecibido').value = '';
      renderCart();
      renderPosMenu();
      closeCartDrawer();

      openTicketModal(pedido, true);
    } catch (e) {
      showToast(`No se pudo registrar el pedido: ${e.message}`, 'error');
    } finally {
      btn.disabled = false;
      btn.textContent = '💾 Registrar Pedido';
    }
  }

  // ==================== TICKET MODAL ====================
  function openTicketModal(pedido, isNew = false) {
    const itemsHtml = pedido.items.map((it) => `
      <div class="ticket-row">
        <span>${it.cantidad}x ${esc(it.nombreProducto)}</span>
        <span>${money(it.subtotal)}</span>
      </div>
      ${it.notasItem ? `<div style="font-size:0.76rem;color:#555;margin:-2px 0 4px 14px;">* ${esc(it.notasItem)}</div>` : ''}
    `).join('');

    $('#ticketModalTitle').textContent = isNew
      ? `¡Pedido ${pedido.codigoPedido} registrado!`
      : `Comprobante ${pedido.codigoPedido}`;

    $('#ticketContent').innerHTML = `
      ${isNew ? `<div class="ticket-success-banner">✓ Pedido registrado correctamente</div>` : ''}
      <div class="ticket-center">
        <div class="ticket-brand">${esc(state.config.name)}</div>
        ${state.config.address ? `<div>${esc(state.config.address)}</div>` : ''}
        ${state.config.phone ? `<div>Tel: ${esc(state.config.phone)}</div>` : ''}
      </div>
      <hr class="ticket-divider" />
      <div class="ticket-row"><span><strong>PEDIDO:</strong></span><span><strong>${esc(pedido.codigoPedido)}</strong></span></div>
      <div class="ticket-row"><span>Fecha:</span><span>${formatFecha(pedido.fechaCreacion)}</span></div>
      <div class="ticket-row"><span>Cliente:</span><span>${esc(pedido.clienteNombre)}</span></div>
      <div class="ticket-row"><span>Atención:</span><span>${esc(pedido.tipoAtencion)}${pedido.numeroMesa ? ` (${esc(pedido.numeroMesa)})` : ''}</span></div>
      ${pedido.direccionEntrega ? `<div style="font-size:0.8rem;margin-top:2px;">Dir: ${esc(pedido.direccionEntrega)}</div>` : ''}
      ${pedido.telefono ? `<div class="ticket-row"><span>Tel:</span><span>${esc(pedido.telefono)}</span></div>` : ''}
      <div class="ticket-row"><span>Pago:</span><span>${esc(pedido.metodoPago)}</span></div>
      <div class="ticket-row"><span>Estado:</span><span>${esc(pedido.estado)}</span></div>
      <hr class="ticket-divider" />
      ${itemsHtml}
      ${pedido.notas ? `<hr class="ticket-divider" /><div style="font-size:0.8rem;"><strong>Nota:</strong> ${esc(pedido.notas)}</div>` : ''}
      <hr class="ticket-divider" />
      <div class="ticket-row"><span>Subtotal:</span><span>${money(pedido.subtotal)}</span></div>
      ${Number(pedido.descuento) > 0 ? `<div class="ticket-row"><span>Descuento:</span><span>- ${money(pedido.descuento)}</span></div>` : ''}
      <div class="ticket-row ticket-total"><span>TOTAL:</span><span>${money(pedido.total)}</span></div>
      ${pedido.metodoPago === 'Efectivo' && pedido.montoRecibido != null ? `
        <hr class="ticket-divider" />
        <div class="ticket-row"><span>Pagó con efectivo:</span><span>${money(pedido.montoRecibido)}</span></div>
        <div class="ticket-row"><span><strong>Vuelto:</strong></span><span><strong>${money(pedido.vuelto ?? 0)}</strong></span></div>
      ` : ''}
      <hr class="ticket-divider" />
      <div class="ticket-center" style="font-size:0.78rem;margin-top:8px;">
        ¡Gracias por tu preferencia!
      </div>
    `;

    $('#goToOrdersAfterTicket').classList.toggle('hidden', !isNew);
    openModal('ticketModal');
  }

  // ==================== VISTA PEDIDOS ====================
  function renderOrders() {
    const tabsContainer = $('#orderStatusTabs');
    const q = state.orderSearch.trim().toLowerCase();

    const baseFiltered = state.pedidos.filter((p) => {
      if (state.orderTipoFilter && p.tipoAtencion !== state.orderTipoFilter) return false;
      if (q) {
        const hay = `${p.codigoPedido} ${p.clienteNombre} ${p.numeroMesa || ''} ${p.telefono || ''}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });

    const countActivos = baseFiltered.filter((p) => ['Pendiente', 'En preparación', 'Listo'].includes(p.estado)).length;
    const tabs = [
      { key: 'Activos', label: 'Activos', cnt: countActivos },
      { key: 'Todos', label: 'Todos', cnt: baseFiltered.length },
      ...ESTADOS_ORDEN.map((est) => ({
        key: est,
        label: est,
        cnt: baseFiltered.filter((p) => p.estado === est).length,
      })),
    ];

    tabsContainer.innerHTML = tabs.map((t) => `
      <button type="button" class="status-tab ${state.orderStatusFilter === t.key ? 'active' : ''}" data-st="${esc(t.key)}">
        <span>${esc(t.label)}</span>
        <span class="cnt">${t.cnt}</span>
      </button>
    `).join('');

    tabsContainer.querySelectorAll('.status-tab').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.orderStatusFilter = btn.dataset.st;
        renderOrders();
      });
    });

    const list = baseFiltered.filter((p) => {
      if (state.orderStatusFilter === 'Todos') return true;
      if (state.orderStatusFilter === 'Activos') return ['Pendiente', 'En preparación', 'Listo'].includes(p.estado);
      return p.estado === state.orderStatusFilter;
    });

    const grid = $('#ordersList');
    if (list.length === 0) {
      grid.innerHTML = `
        <div class="empty-state">
          <div class="ico">📋</div>
          <h3>No hay pedidos en esta vista</h3>
          <p>Registra un nuevo pedido desde la pestaña "Nuevo Pedido" o cambia el filtro.</p>
        </div>
      `;
      return;
    }

    grid.innerHTML = list.map((p) => {
      const slug = estadoSlug(p.estado);
      const nextBtn = getNextActionButton(p);
      return `
        <article class="order-card estado-${slug}">
          <div class="order-head">
            <div>
              <div class="order-code">${esc(p.codigoPedido)}</div>
              <div class="order-meta">${formatFecha(p.fechaCreacion)} • ${esc(p.metodoPago)}</div>
            </div>
            <span class="status-badge ${slug}">${esc(p.estado)}</span>
          </div>

          <div class="order-customer">
            <span>👤 <strong>${esc(p.clienteNombre)}</strong></span>
            <span>${p.tipoAtencion === 'Mesa' ? `🪑 ${esc(p.numeroMesa || 'Mesa')}` : p.tipoAtencion === 'Delivery' ? '🛵 Delivery' : '🛍️ Para llevar'}</span>
            ${p.telefono ? `<span>📞 ${esc(p.telefono)}</span>` : ''}
            ${p.direccionEntrega ? `<span>📍 ${esc(p.direccionEntrega)}</span>` : ''}
          </div>

          <ul class="order-items-list">
            ${p.items.map((it) => `
              <li>
                <div>
                  <strong>${it.cantidad}×</strong> ${esc(it.nombreProducto)}
                  ${it.notasItem ? `<span class="order-item-note">“${esc(it.notasItem)}”</span>` : ''}
                </div>
                <span>${money(it.subtotal)}</span>
              </li>
            `).join('')}
          </ul>

          ${p.notas ? `<div class="order-notes-box">📝 ${esc(p.notas)}</div>` : ''}

          ${p.metodoPago === 'Efectivo' && p.montoRecibido != null ? `
            <div class="order-cash-line">
              <span>💵 Pagó con: <strong>${money(p.montoRecibido)}</strong></span>
              <span>Vuelto: <strong>${money(p.vuelto ?? 0)}</strong></span>
            </div>
          ` : ''}

          <div class="order-total-row">
            <span>Total${Number(p.descuento) > 0 ? ` (desc. ${money(p.descuento)})` : ''}</span>
            <span>${money(p.total)}</span>
          </div>

          <div class="order-actions">
            ${nextBtn}
            <button type="button" class="btn-secondary btn-sm" data-ticket="${p.id}">🖨️ Ticket</button>
            ${p.estado !== 'Entregado' && p.estado !== 'Cancelado'
              ? `<button type="button" class="btn-danger-soft btn-sm" data-setestado="${p.id}" data-estado="Cancelado">Cancelar</button>`
              : ''}
          </div>
        </article>
      `;
    }).join('');

    grid.querySelectorAll('[data-setestado]').forEach((btn) => {
      btn.addEventListener('click', () =>
        changeOrderStatus(Number(btn.dataset.setestado), btn.dataset.estado)
      );
    });
    grid.querySelectorAll('[data-ticket]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const pedido = state.pedidos.find((p) => p.id === Number(btn.dataset.ticket));
        if (pedido) openTicketModal(pedido, false);
      });
    });
  }

  function getNextActionButton(p) {
    if (p.estado === 'Pendiente') {
      return `<button type="button" class="btn-warn-soft btn-sm" data-setestado="${p.id}" data-estado="En preparación">🔥 Preparar</button>`;
    }
    if (p.estado === 'En preparación') {
      return `<button type="button" class="btn-ok-soft btn-sm" data-setestado="${p.id}" data-estado="Listo">✅ Marcar listo</button>`;
    }
    if (p.estado === 'Listo') {
      return `<button type="button" class="btn-primary btn-sm" data-setestado="${p.id}" data-estado="Entregado">🎉 Entregar</button>`;
    }
    return '';
  }

  async function changeOrderStatus(id, estado) {
    try {
      const updated = await api(`/api/pedidos/${id}/estado`, {
        method: 'PATCH',
        body: JSON.stringify({ estado }),
      });
      const idx = state.pedidos.findIndex((p) => p.id === id);
      if (idx !== -1) state.pedidos[idx] = updated;
      updatePendingBadge();
      renderOrders();
      showToast(`Pedido ${updated.codigoPedido} actualizado a "${estado}"`, 'success');
    } catch (e) {
      showToast(`Error al actualizar pedido: ${e.message}`, 'error');
    }
  }

  // ==================== VISTA ADMINISTRAR MENÚ ====================
  function renderAdminCategories() {
    const container = $('#adminCategoryPills');
    let html = `<button type="button" class="cat-pill ${state.adminCategoryId === null ? 'active' : ''}" data-acat="">Todas</button>`;
    for (const c of state.categorias) {
      html += `<button type="button" class="cat-pill ${state.adminCategoryId === c.id ? 'active' : ''}" data-acat="${c.id}">${esc(c.icono)} ${esc(c.nombre)}</button>`;
    }
    container.innerHTML = html;
    container.querySelectorAll('.cat-pill').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.adminCategoryId = btn.dataset.acat ? Number(btn.dataset.acat) : null;
        renderAdminCategories();
        renderAdminProducts();
      });
    });

    // Sync select inside product modal
    const sel = $('#prodCategoria');
    sel.innerHTML = state.categorias.map((c) =>
      `<option value="${c.id}">${esc(c.icono)} ${esc(c.nombre)}</option>`
    ).join('');
  }

  function renderAdminProducts() {
    const tbody = $('#adminProductsBody');
    const q = state.adminSearch.trim().toLowerCase();
    const list = state.productos.filter((p) => {
      if (state.adminCategoryId !== null && p.categoriaId !== state.adminCategoryId) return false;
      if (q && !`${p.nombre} ${p.descripcion} ${p.categoriaNombre}`.toLowerCase().includes(q)) return false;
      return true;
    });

    if (list.length === 0) {
      tbody.innerHTML = `<tr><td colspan="6" style="text-align:center;padding:28px;color:var(--text-muted);">No hay productos que coincidan.</td></tr>`;
      return;
    }

    tbody.innerHTML = list.map((p) => {
      const tint = hexToRgba(p.categoriaColorHex, 0.14);
      return `
        <tr>
          <td>
            <div class="prod-cell">
              <div class="prod-cell-ico" style="background:${tint};">${esc(p.icono)}</div>
              <div>
                <strong>${esc(p.nombre)}</strong> ${p.destacado ? '⭐' : ''}
                <div class="prod-cell-desc">${esc(p.descripcion)}</div>
              </div>
            </div>
          </td>
          <td>
            <span class="cat-tag" style="background:${tint};color:${esc(p.categoriaColorHex)};">${esc(p.categoriaNombre)}</span>
          </td>
          <td class="num"><strong>${money(p.precio)}</strong></td>
          <td class="num">${p.tiempoPrepMin} min</td>
          <td>
            <button type="button" class="btn-sm ${p.disponible ? 'btn-ok-soft' : 'btn-danger-soft'}" data-toggle="${p.id}" data-disp="${!p.disponible}">
              ${p.disponible ? 'Disponible' : 'Agotado'}
            </button>
          </td>
          <td class="actions-col">
            <button type="button" class="btn-secondary btn-sm" data-edit="${p.id}">Editar</button>
            <button type="button" class="btn-danger-soft btn-sm" data-del="${p.id}">Eliminar</button>
          </td>
        </tr>
      `;
    }).join('');

    tbody.querySelectorAll('[data-toggle]').forEach((btn) =>
      btn.addEventListener('click', () => toggleDisponibilidad(Number(btn.dataset.toggle), btn.dataset.disp === 'true'))
    );
    tbody.querySelectorAll('[data-edit]').forEach((btn) =>
      btn.addEventListener('click', () => openProductModal(Number(btn.dataset.edit)))
    );
    tbody.querySelectorAll('[data-del]').forEach((btn) =>
      btn.addEventListener('click', () => deleteProducto(Number(btn.dataset.del)))
    );
  }

  function openProductModal(id = null) {
    renderAdminCategories();
    const form = $('#productForm');
    form.reset();

    if (id) {
      const p = state.productos.find((x) => x.id === id);
      if (!p) return;
      $('#productModalTitle').textContent = 'Editar producto';
      $('#prodId').value = p.id;
      $('#prodNombre').value = p.nombre;
      $('#prodCategoria').value = p.categoriaId;
      $('#prodIcono').value = p.icono;
      $('#prodPrecio').value = Number(p.precio).toFixed(2);
      $('#prodTiempo').value = p.tiempoPrepMin;
      $('#prodDescripcion').value = p.descripcion;
      $('#prodDisponible').checked = p.disponible;
      $('#prodDestacado').checked = p.destacado;
    } else {
      $('#productModalTitle').textContent = 'Nuevo producto';
      $('#prodId').value = '';
      $('#prodIcono').value = '🍽️';
      $('#prodTiempo').value = '10';
      $('#prodDisponible').checked = true;
      $('#prodDestacado').checked = false;
      if (state.adminCategoryId) $('#prodCategoria').value = state.adminCategoryId;
    }

    openModal('productModal');
  }

  async function submitProductForm(ev) {
    ev.preventDefault();
    const id = $('#prodId').value ? Number($('#prodId').value) : null;
    const payload = {
      categoriaId: Number($('#prodCategoria').value),
      nombre: $('#prodNombre').value.trim(),
      descripcion: $('#prodDescripcion').value.trim(),
      precio: Number($('#prodPrecio').value),
      icono: $('#prodIcono').value.trim() || '🍽️',
      disponible: $('#prodDisponible').checked,
      destacado: $('#prodDestacado').checked,
      tiempoPrepMin: Number($('#prodTiempo').value || 10),
    };

    if (!payload.nombre || Number.isNaN(payload.precio) || payload.precio < 0) {
      showToast('Completa el nombre y un precio válido.', 'error');
      return;
    }

    try {
      if (id) {
        await api(`/api/productos/${id}`, { method: 'PUT', body: JSON.stringify(payload) });
        showToast('Producto actualizado.', 'success');
      } else {
        await api('/api/productos', { method: 'POST', body: JSON.stringify(payload) });
        showToast('Producto creado.', 'success');
      }
      closeModal('productModal');
      await Promise.all([loadCategorias(), loadProductos()]);
      renderAll();
    } catch (e) {
      showToast(`Error: ${e.message}`, 'error');
    }
  }

  async function toggleDisponibilidad(id, disponible) {
    try {
      await api(`/api/productos/${id}/disponibilidad`, {
        method: 'PATCH',
        body: JSON.stringify({ disponible }),
      });
      const p = state.productos.find((x) => x.id === id);
      if (p) p.disponible = disponible;
      renderAll();
      showToast(disponible ? 'Producto marcado como disponible.' : 'Producto marcado como agotado.', 'success');
    } catch (e) {
      showToast(`Error: ${e.message}`, 'error');
    }
  }

  async function deleteProducto(id) {
    const p = state.productos.find((x) => x.id === id);
    if (!p) return;
    if (!confirm(`¿Eliminar "${p.nombre}" de la base de datos?`)) return;

    try {
      await api(`/api/productos/${id}`, { method: 'DELETE' });
      showToast('Producto eliminado.', 'success');
      await Promise.all([loadCategorias(), loadProductos()]);
      renderAll();
    } catch (e) {
      showToast(e.message, 'error');
    }
  }

  async function submitCategoryForm(ev) {
    ev.preventDefault();
    const payload = {
      nombre: $('#catNombre').value.trim(),
      descripcion: $('#catDescripcion').value.trim(),
      icono: $('#catIcono').value.trim() || '🍽️',
      colorHex: $('#catColor').value || '#D9532F',
      ordenVisual: $('#catOrden').value ? Number($('#catOrden').value) : null,
    };

    if (!payload.nombre) {
      showToast('Ingresa el nombre de la categoría.', 'error');
      return;
    }

    try {
      await api('/api/categorias', { method: 'POST', body: JSON.stringify(payload) });
      showToast(`Categoría "${payload.nombre}" creada.`, 'success');
      $('#categoryForm').reset();
      closeModal('categoryModal');
      await loadCategorias();
      renderAll();
    } catch (e) {
      showToast(`Error: ${e.message}`, 'error');
    }
  }

  // ==================== DASHBOARD ====================
  function renderDashboard() {
    const s = state.stats;
    if (s) {
      $('#kpiGrid').innerHTML = `
        <div class="kpi-card">
          <div class="kpi-label">Pedidos de hoy</div>
          <div class="kpi-value">${s.pedidosHoy}</div>
          <div class="kpi-sub">${s.entregadosHoy} entregados hoy</div>
        </div>
        <div class="kpi-card">
          <div class="kpi-label">Ventas de hoy</div>
          <div class="kpi-value">${money(s.ventasHoy)}</div>
          <div class="kpi-sub">Ticket promedio: ${money(s.ticketPromedioHoy)}</div>
        </div>
        <div class="kpi-card">
          <div class="kpi-label">En cocina / activos</div>
          <div class="kpi-value">${s.pendientesCount + s.enPreparacionCount + s.listosCount}</div>
          <div class="kpi-sub">${s.pendientesCount} pend. • ${s.enPreparacionCount} prep. • ${s.listosCount} listos</div>
        </div>
        <div class="kpi-card">
          <div class="kpi-label">Histórico total</div>
          <div class="kpi-value">${s.totalPedidosHistorico}</div>
          <div class="kpi-sub">Pedidos registrados</div>
        </div>
      `;

      const topList = $('#topProductsList');
      if (s.topProductos.length === 0) {
        topList.innerHTML = `<p style="color:var(--text-muted);font-size:0.86rem;margin:0;">Aún no hay pedidos registrados. ¡Crea tu primer pedido para ver el ranking!</p>`;
      } else {
        const maxU = Math.max(...s.topProductos.map((x) => x.unidadesVendidas), 1);
        topList.innerHTML = s.topProductos.map((x) => `
          <div>
            <div class="bar-row-head">
              <span>${esc(x.nombreProducto)}</span>
              <span>${x.unidadesVendidas} und • ${money(x.totalVendido)}</span>
            </div>
            <div class="bar-track">
              <div class="bar-fill" style="width:${Math.round((x.unidadesVendidas / maxU) * 100)}%;"></div>
            </div>
          </div>
        `).join('');
      }

      const catList = $('#categorySalesList');
      const maxC = Math.max(...s.ventasPorCategoria.map((x) => Number(x.totalVendido)), 1);
      catList.innerHTML = s.ventasPorCategoria.map((c) => `
        <div>
          <div class="bar-row-head">
            <span>${esc(c.categoriaNombre)}</span>
            <span>${c.unidadesVendidas} und • ${money(c.totalVendido)}</span>
          </div>
          <div class="bar-track">
            <div class="bar-fill" style="width:${Math.round((Number(c.totalVendido) / maxC) * 100)}%;background:${esc(c.colorHex)};"></div>
          </div>
        </div>
      `).join('');
    }
  }

  // ==================== MODALES Y DRAWER ====================
  function openModal(id) {
    $(`#${id}`).classList.remove('hidden');
  }

  function closeModal(id) {
    $(`#${id}`).classList.add('hidden');
  }

  function openCartDrawer() {
    $('#cartDrawer').classList.add('open');
    $('#drawerBackdrop').classList.remove('hidden');
  }

  function closeCartDrawer() {
    $('#cartDrawer').classList.remove('open');
    $('#drawerBackdrop').classList.add('hidden');
  }

  // ==================== EVENTOS ====================
  function bindEvents() {
    $$('.nav-tab').forEach((btn) =>
      btn.addEventListener('click', () => switchView(btn.dataset.view))
    );

    // POS search
    const posSearch = $('#posSearch');
    const clearBtn = $('#posSearchClear');
    posSearch.addEventListener('input', () => {
      state.posSearch = posSearch.value;
      clearBtn.classList.toggle('hidden', !posSearch.value);
      renderPosMenu();
    });
    clearBtn.addEventListener('click', () => {
      posSearch.value = '';
      state.posSearch = '';
      clearBtn.classList.add('hidden');
      renderPosMenu();
      posSearch.focus();
    });

    $('#posOnlyAvailable').addEventListener('change', (ev) => {
      state.posOnlyAvailable = ev.target.checked;
      renderPosCategories();
      renderPosMenu();
    });

    // Tipo de atención
    $$('#tipoAtencionGroup .seg-btn').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.tipoAtencion = btn.dataset.value;
        $$('#tipoAtencionGroup .seg-btn').forEach((b) => b.classList.toggle('active', b === btn));
        $('#mesaField').classList.toggle('hidden', state.tipoAtencion !== 'Mesa');
        $('#deliveryField').classList.toggle('hidden', state.tipoAtencion !== 'Delivery');
      });
    });

    $('#descuento').addEventListener('input', updateCartTotals);
    $('#metodoPago').addEventListener('change', () => updateCashBox());
    $('#montoRecibido').addEventListener('input', () => updateCashBox());
    $('#clearCartBtn').addEventListener('click', clearCart);
    $('#orderForm').addEventListener('submit', submitOrder);

    // Drawer móvil
    $('#mobileCartBtn').addEventListener('click', openCartDrawer);
    $('#closeCartDrawerBtn').addEventListener('click', closeCartDrawer);
    $('#drawerBackdrop').addEventListener('click', closeCartDrawer);

    // Pedidos
    $('#ordersSearch').addEventListener('input', (ev) => {
      state.orderSearch = ev.target.value;
      renderOrders();
    });
    $('#ordersTipoFilter').addEventListener('change', (ev) => {
      state.orderTipoFilter = ev.target.value;
      renderOrders();
    });
    $('#refreshOrdersBtn').addEventListener('click', () =>
      loadPedidos().then(() => {
        renderOrders();
        showToast('Pedidos actualizados.', 'info');
      })
    );

    // Admin Menú
    $('#adminSearch').addEventListener('input', (ev) => {
      state.adminSearch = ev.target.value;
      renderAdminProducts();
    });
    $('#newProductBtn').addEventListener('click', () => openProductModal(null));
    $('#newCategoryBtn').addEventListener('click', () => openModal('categoryModal'));
    $('#productForm').addEventListener('submit', submitProductForm);
    $('#categoryForm').addEventListener('submit', submitCategoryForm);

    // Resumen
    $('#refreshStatsBtn').addEventListener('click', () =>
      loadStats().then(() => {
        renderDashboard();
        showToast('Resumen actualizado.', 'info');
      })
    );

    // Ticket modal
    $('#printTicketBtn').addEventListener('click', () => window.print());
    $('#goToOrdersAfterTicket').addEventListener('click', () => {
      closeModal('ticketModal');
      switchView('pedidos');
    });

    // Cerrar modales
    $$('[data-close]').forEach((btn) =>
      btn.addEventListener('click', () => closeModal(btn.dataset.close))
    );
    $$('.modal-backdrop').forEach((bd) =>
      bd.addEventListener('click', (ev) => {
        if (ev.target === bd) bd.classList.add('hidden');
      })
    );

    // Atajos de teclado
    document.addEventListener('keydown', (ev) => {
      if (ev.key === 'Escape') {
        $$('.modal-backdrop').forEach((m) => m.classList.add('hidden'));
        closeCartDrawer();
      } else if (ev.key === '/' && state.activeView === 'pos' && !['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement?.tagName)) {
        ev.preventDefault();
        $('#posSearch').focus();
      }
    });
  }

  document.addEventListener('DOMContentLoaded', init);
})();
