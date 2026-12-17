const state = {
  accessToken: localStorage.getItem("ecom_access") || "",
  refreshToken: localStorage.getItem("ecom_refresh") || "",
  user: JSON.parse(localStorage.getItem("ecom_user") || "null"),
  products: [],
  cart: [],
  orders: []
};

let searchTimer = null;

function esc(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#39;");
}

function showToast(msg) {
  const el = document.getElementById("toast");
  el.textContent = msg;
  el.classList.remove("hidden");
  clearTimeout(showToast._timer);
  showToast._timer = setTimeout(() => el.classList.add("hidden"), 3200);
}

async function apiFetch(path, options = {}) {
  const method = (options.method || "GET").toUpperCase();
  const headers = { ...(options.headers || {}) };
  if (options.body !== undefined && !headers["Content-Type"]) {
    headers["Content-Type"] = "application/json";
  }
  if (state.accessToken && !options.skipAuth) {
    headers["Authorization"] = `Bearer ${state.accessToken}`;
  }

  const reqPayload = {
    method,
    url: path,
    headers: { ...headers, ...(headers.Authorization ? { Authorization: "Bearer <jwt>" } : {}) },
    body: options.rawBody ?? options.body ?? null
  };
  document.getElementById("inspectorRequest").textContent = JSON.stringify(reqPayload, null, 2);

  const started = performance.now();
  const fetchBody = options.rawBody !== undefined
    ? options.rawBody
    : options.body !== undefined
      ? JSON.stringify(options.body)
      : undefined;

  const res = await fetch(path, { method, headers, body: fetchBody });
  const elapsed = Math.round(performance.now() - started);
  const text = await res.text();

  let json = null;
  try {
    json = text ? JSON.parse(text) : null;
  } catch {
    json = { raw: text };
  }

  const replayed = res.headers.get("X-Idempotent-Replayed");
  document.getElementById("inspectorMeta").textContent =
    `${method} ${path} → ${res.status} (${elapsed} ms)` + (replayed ? ` • X-Idempotent-Replayed: ${replayed}` : "");
  document.getElementById("inspectorResponse").textContent = JSON.stringify(json, null, 2);

  return { ok: res.ok, status: res.status, data: json, headers: res.headers };
}

function clearInspector() {
  document.getElementById("inspectorMeta").textContent = "Ready";
  document.getElementById("inspectorRequest").textContent = "// Trigger any action to inspect the raw HTTP request";
  document.getElementById("inspectorResponse").textContent = "// Response JSON & headers will appear here";
}

function saveSession(authData) {
  state.user = authData.user;
  state.accessToken = authData.tokens.accessToken;
  state.refreshToken = authData.tokens.refreshToken;
  localStorage.setItem("ecom_user", JSON.stringify(state.user));
  localStorage.setItem("ecom_access", state.accessToken);
  localStorage.setItem("ecom_refresh", state.refreshToken);
  renderSession();
}

function clearSession() {
  state.user = null;
  state.accessToken = "";
  state.refreshToken = "";
  state.orders = [];
  localStorage.removeItem("ecom_user");
  localStorage.removeItem("ecom_access");
  localStorage.removeItem("ecom_refresh");
  renderSession();
  renderOrders();
}

function decodeJwtPayload(token) {
  if (!token) return null;
  try {
    const part = token.split(".")[1].replaceAll("-", "+").replaceAll("_", "/");
    return JSON.parse(atob(part));
  } catch {
    return null;
  }
}

function renderSession() {
  const badge = document.getElementById("sessionBadge");
  const expiry = document.getElementById("tokenExpiry");
  const isAuthed = Boolean(state.accessToken && state.user);
  const isAdmin = state.user?.role === "Admin";

  document.getElementById("btnRefresh").disabled = !state.refreshToken;
  document.getElementById("btnMe").disabled = !isAuthed;
  document.getElementById("btnLogout").disabled = !state.refreshToken;
  document.getElementById("btnToggleCreateProduct").classList.toggle("hidden", !isAdmin);

  if (!isAuthed) {
    badge.textContent = "Guest (Unauthenticated)";
    badge.className = "session-pill guest";
    expiry.textContent = "";
    document.getElementById("jwtClaimsView").textContent = "Not signed in.";
    document.getElementById("refreshTokenView").textContent = "None";
    return;
  }

  badge.textContent = `${state.user.name} (${state.user.role})`;
  badge.className = `session-pill ${isAdmin ? "admin" : "customer"}`;

  const claims = decodeJwtPayload(state.accessToken);
  if (claims?.exp) {
    expiry.textContent = `Expires ${new Date(claims.exp * 1000).toLocaleTimeString()}`;
  }
  document.getElementById("jwtClaimsView").textContent = JSON.stringify(claims, null, 2);
  document.getElementById("refreshTokenView").textContent = state.refreshToken || "None";
}

function switchTab(name) {
  document.querySelectorAll(".tab").forEach((b) => b.classList.toggle("active", b.dataset.tab === name));
  document.querySelectorAll(".tab-panel").forEach((p) => p.classList.toggle("active", p.id === `tab-${name}`));
  if (name === "orders" || name === "payments") {
    if (state.accessToken) loadOrders();
  }
}

async function checkHealth() {
  const pill = document.getElementById("healthBadge");
  try {
    const res = await fetch("/api/v1/health");
    const body = await res.json();
    if (res.ok && body?.data) {
      pill.className = "health-pill healthy";
      pill.innerHTML = `<span class="dot"></span><span>${esc(body.data.status)} • ${body.data.activeProducts} products • ${body.data.totalOrders} orders</span>`;
    } else {
      throw new Error("Degraded");
    }
  } catch {
    pill.className = "health-pill error";
    pill.innerHTML = `<span class="dot"></span><span>API Unreachable</span>`;
  }
}

async function demoLogin(email, password) {
  const res = await apiFetch("/api/v1/auth/login", {
    method: "POST",
    body: { email, password },
    skipAuth: true
  });
  if (res.ok && res.data?.data) {
    saveSession(res.data.data);
    showToast(`Signed in as ${res.data.data.user.role}: ${res.data.data.user.email}`);
    loadOrders();
  } else {
    showToast(res.data?.error?.message || "Login failed");
  }
}

function openAuthModal() { document.getElementById("authModal").classList.remove("hidden"); }
function closeAuthModal() { document.getElementById("authModal").classList.add("hidden"); }

async function submitLogin(e) {
  e.preventDefault();
  const email = document.getElementById("loginEmail").value;
  const password = document.getElementById("loginPassword").value;
  await demoLogin(email, password);
  closeAuthModal();
}

async function submitRegister(e) {
  e.preventDefault();
  const name = document.getElementById("regName").value;
  const email = document.getElementById("regEmail").value;
  const password = document.getElementById("regPassword").value;
  const res = await apiFetch("/api/v1/auth/register", {
    method: "POST",
    body: { name, email, password },
    skipAuth: true
  });
  if (res.ok && res.data?.data) {
    saveSession(res.data.data);
    closeAuthModal();
    showToast("Account registered & authenticated!");
  } else {
    showToast(res.data?.error?.message || "Registration failed");
  }
}

async function refreshTokens() {
  if (!state.refreshToken) return;
  const res = await apiFetch("/api/v1/auth/refresh", {
    method: "POST",
    body: { refreshToken: state.refreshToken },
    skipAuth: true
  });
  if (res.ok && res.data?.data) {
    saveSession(res.data.data);
    showToast("JWT & Refresh Token rotated!");
  } else {
    showToast(res.data?.error?.message || "Refresh failed");
  }
}

async function fetchMe() {
  const res = await apiFetch("/api/v1/auth/me");
  if (res.ok) showToast("Fetched /api/v1/auth/me");
}

async function logout() {
  if (state.refreshToken) {
    await apiFetch("/api/v1/auth/logout", {
      method: "POST",
      body: { refreshToken: state.refreshToken },
      skipAuth: true
    });
  }
  clearSession();
  showToast("Logged out & refresh token revoked.");
}

async function loadCategories() {
  const res = await fetch("/api/v1/products/categories");
  const body = await res.json();
  const select = document.getElementById("categoryFilter");
  const current = select.value;
  select.innerHTML = `<option value="">All Categories</option>`;
  (body?.data || []).forEach((c) => {
    const opt = document.createElement("option");
    opt.value = c.category;
    opt.textContent = `${c.category} (${c.productCount})`;
    select.appendChild(opt);
  });
  select.value = current;
}

function debouncedLoadProducts() {
  clearTimeout(searchTimer);
  searchTimer = setTimeout(loadProducts, 250);
}

async function loadProducts() {
  const params = new URLSearchParams();
  const search = document.getElementById("searchInput").value.trim();
  const category = document.getElementById("categoryFilter").value;
  const sortBy = document.getElementById("sortSelect").value;
  const inStock = document.getElementById("inStockOnly").checked;

  if (search) params.set("search", search);
  if (category) params.set("category", category);
  if (sortBy) params.set("sortBy", sortBy);
  if (inStock) params.set("inStock", "true");
  params.set("pageSize", "24");

  const res = await apiFetch(`/api/v1/products?${params.toString()}`, { skipAuth: true });
  state.products = res.data?.data?.items || [];
  renderProducts();
}

function renderProducts() {
  const grid = document.getElementById("productGrid");
  const isAdmin = state.user?.role === "Admin";
  if (!state.products.length) {
    grid.innerHTML = `<p class="muted">No matching products found.</p>`;
    return;
  }

  grid.innerHTML = state.products.map((p) => `
    <article class="product-card">
      ${p.imageUrl ? `<img class="product-img" src="${esc(p.imageUrl)}" alt="${esc(p.name)}" />` : ""}
      <div class="product-body">
        <div class="product-top">
          <span>${esc(p.category)} • ${esc(p.sku)}</span>
          <span>★ ${p.rating}</span>
        </div>
        <h4 class="product-title">${esc(p.name)}</h4>
        <p class="product-desc">${esc(p.description)}</p>
        <div class="product-foot">
          <div>
            <div class="price">$${Number(p.price).toFixed(2)}</div>
            <div class="muted">${p.stock > 0 ? `${p.stock} in stock` : "Out of stock"}</div>
          </div>
          <div class="row-gap">
            <button class="btn btn-primary btn-sm" onclick="addToCart('${esc(p.id)}')" ${p.stock <= 0 ? "disabled" : ""}>+ Cart</button>
            ${isAdmin ? `<button class="btn btn-danger btn-sm" onclick="deleteProduct('${esc(p.id)}')">Del</button>` : ""}
          </div>
        </div>
      </div>
    </article>
  `).join("");
}

function toggleCreateProduct() {
  document.getElementById("createProductForm").classList.toggle("hidden");
}

async function createProduct(e) {
  e.preventDefault();
  const fd = new FormData(e.target);
  const body = {
    sku: fd.get("sku"),
    name: fd.get("name"),
    category: fd.get("category"),
    price: Number(fd.get("price")),
    stock: Number(fd.get("stock")),
    imageUrl: fd.get("imageUrl") || null,
    description: fd.get("description")
  };
  const res = await apiFetch("/api/v1/products", { method: "POST", body });
  if (res.ok) {
    e.target.reset();
    toggleCreateProduct();
    showToast("Product created!");
    await loadCategories();
    await loadProducts();
  } else {
    showToast(res.data?.error?.message || "Failed to create product");
  }
}

async function deleteProduct(id) {
  const res = await apiFetch(`/api/v1/products/${id}`, { method: "DELETE" });
  if (res.ok) {
    showToast("Product deactivated (soft-deleted).");
    await loadCategories();
    await loadProducts();
  } else {
    showToast(res.data?.error?.message || "Delete failed");
  }
}

function addToCart(productId) {
  const product = state.products.find((p) => p.id === productId);
  if (!product) return;
  const existing = state.cart.find((c) => c.productId === productId);
  if (existing) {
    existing.quantity += 1;
  } else {
    state.cart.push({ productId, name: product.name, price: Number(product.price), quantity: 1 });
  }
  renderCart();
  showToast(`Added ${product.name} to cart`);
}

function clearCart() {
  state.cart = [];
  renderCart();
}

function updateCartQty(productId, delta) {
  const item = state.cart.find((c) => c.productId === productId);
  if (!item) return;
  item.quantity += delta;
  if (item.quantity <= 0) {
    state.cart = state.cart.filter((c) => c.productId !== productId);
  }
  renderCart();
}

function renderCart() {
  const totalQty = state.cart.reduce((s, i) => s + i.quantity, 0);
  document.getElementById("cartCountBadge").textContent = String(totalQty);
  const container = document.getElementById("cartItems");
  if (!state.cart.length) {
    container.innerHTML = `<p class="muted">Cart is empty. Add products from the Catalog tab.</p>`;
    return;
  }
  const subtotal = state.cart.reduce((s, i) => s + i.price * i.quantity, 0);
  container.innerHTML = state.cart.map((item) => `
    <div class="list-item">
      <div>
        <strong>${esc(item.name)}</strong>
        <div class="muted">$${item.price.toFixed(2)} × ${item.quantity}</div>
      </div>
      <div class="row-gap">
        <button class="btn btn-secondary btn-sm" onclick="updateCartQty('${esc(item.productId)}', -1)">-</button>
        <button class="btn btn-secondary btn-sm" onclick="updateCartQty('${esc(item.productId)}', 1)">+</button>
      </div>
    </div>
  `).join("") + `<div class="row-between"><strong>Estimated Subtotal</strong><strong>$${subtotal.toFixed(2)}</strong></div>`;
}

function generateIdempotencyKey() {
  document.getElementById("idempotencyKeyInput").value = `idem_${crypto.randomUUID().slice(0, 8)}`;
}

async function placeOrder() {
  if (!state.accessToken) {
    showToast("Sign in first to place an order.");
    return;
  }
  if (!state.cart.length) {
    showToast("Add at least one product to the cart.");
    return;
  }

  let idemKey = document.getElementById("idempotencyKeyInput").value.trim();
  if (!idemKey) {
    generateIdempotencyKey();
    idemKey = document.getElementById("idempotencyKeyInput").value.trim();
  }

  const coupon = document.getElementById("couponInput").value.trim() || null;
  const body = {
    items: state.cart.map((c) => ({ productId: c.productId, quantity: c.quantity })),
    couponCode: coupon,
    shippingAddress: {
      fullName: document.getElementById("shipFullName").value,
      line1: document.getElementById("shipLine1").value,
      city: document.getElementById("shipCity").value,
      state: document.getElementById("shipState").value,
      postalCode: document.getElementById("shipPostal").value,
      country: document.getElementById("shipCountry").value
    }
  };

  const res = await apiFetch("/api/v1/orders", {
    method: "POST",
    headers: { "Idempotency-Key": idemKey },
    body
  });

  if (res.ok && res.data?.data) {
    const replayed = res.headers.get("X-Idempotent-Replayed") === "true";
    showToast(replayed
      ? `Idempotent replay! Returned existing ${res.data.data.orderNumber}`
      : `Order ${res.data.data.orderNumber} created!`);
    await loadOrders();
    await loadProducts();
    await checkHealth();
  } else {
    showToast(res.data?.error?.message || "Order creation failed");
  }
}

async function loadOrders() {
  if (!state.accessToken) return;
  const res = await apiFetch("/api/v1/orders?pageSize=20");
  state.orders = res.data?.data?.items || [];
  renderOrders();
  syncPaymentOrderSelect();
}

function renderOrders() {
  const container = document.getElementById("ordersList");
  if (!state.accessToken) {
    container.innerHTML = `<p class="muted">Sign in to view your orders (or all orders as Admin).</p>`;
    return;
  }
  if (!state.orders.length) {
    container.innerHTML = `<p class="muted">No orders yet.</p>`;
    return;
  }
  const isAdmin = state.user?.role === "Admin";
  container.innerHTML = state.orders.map((o) => `
    <div class="order-card">
      <div class="row-between">
        <strong>${esc(o.orderNumber)}</strong>
        <span class="status-badge ${esc(o.status)}">${esc(o.status)}</span>
      </div>
      <div class="muted">
        Total: <strong>$${Number(o.totalAmount).toFixed(2)}</strong>
        (Sub $${Number(o.subtotal).toFixed(2)} + Tax $${Number(o.taxAmount).toFixed(2)} + Ship $${Number(o.shippingAmount).toFixed(2)}${o.discountAmount > 0 ? ` - Disc $${Number(o.discountAmount).toFixed(2)}` : ""})
      </div>
      <div class="muted small">${o.items.map((i) => `${i.quantity}× ${esc(i.productName)}`).join(", ")}</div>
      <div class="row-gap">
        <button class="btn btn-secondary btn-sm" onclick="selectOrderForPayment('${esc(o.id)}')">Pay / Inspect</button>
        ${(o.status === "Pending" || o.status === "Processing")
          ? `<button class="btn btn-danger btn-sm" onclick="cancelOrder('${esc(o.id)}')">Cancel</button>`
          : ""}
        ${isAdmin && o.status === "Paid"
          ? `<button class="btn btn-accent btn-sm" onclick="updateOrderStatus('${esc(o.id)}', 'Processing')">Mark Processing</button>`
          : ""}
        ${isAdmin && o.status === "Processing"
          ? `<button class="btn btn-accent btn-sm" onclick="updateOrderStatus('${esc(o.id)}', 'Shipped')">Mark Shipped</button>`
          : ""}
        ${isAdmin && o.status === "Shipped"
          ? `<button class="btn btn-accent btn-sm" onclick="updateOrderStatus('${esc(o.id)}', 'Delivered')">Mark Delivered</button>`
          : ""}
      </div>
    </div>
  `).join("");
}

async function cancelOrder(id) {
  const res = await apiFetch(`/api/v1/orders/${id}/cancel`, { method: "POST" });
  if (res.ok) {
    showToast("Order cancelled & inventory restored.");
    await loadOrders();
    await loadProducts();
  } else {
    showToast(res.data?.error?.message || "Cancel failed");
  }
}

async function updateOrderStatus(id, status) {
  const res = await apiFetch(`/api/v1/orders/${id}/status`, {
    method: "PATCH",
    body: { status }
  });
  if (res.ok) {
    showToast(`Order transitioned to ${status}`);
    await loadOrders();
  } else {
    showToast(res.data?.error?.message || "Status update failed");
  }
}

function selectOrderForPayment(orderId) {
  switchTab("payments");
  document.getElementById("paymentOrderSelect").value = orderId;
  loadPaymentsForSelectedOrder();
}

function syncPaymentOrderSelect() {
  const select = document.getElementById("paymentOrderSelect");
  const prev = select.value;
  select.innerHTML = state.orders.map((o) =>
    `<option value="${esc(o.id)}">${esc(o.orderNumber)} — $${Number(o.totalAmount).toFixed(2)} (${esc(o.status)})</option>`
  ).join("");
  if (prev && state.orders.some((o) => o.id === prev)) {
    select.value = prev;
  }
  if (select.value) {
    loadPaymentsForSelectedOrder();
  }
}

async function createPaymentIntent() {
  const orderId = document.getElementById("paymentOrderSelect").value;
  if (!orderId) return showToast("Select an order first.");
  const res = await apiFetch("/api/v1/payments/intent", {
    method: "POST",
    body: { orderId, provider: "StripeSimulator" }
  });
  if (res.ok && res.data?.data) {
    document.getElementById("activeIntentId").value = res.data.data.providerIntentId;
    showToast(`Intent ready: ${res.data.data.providerIntentId}`);
    await loadPaymentsForSelectedOrder();
  } else {
    showToast(res.data?.error?.message || "Create intent failed");
  }
}

async function confirmPayment() {
  const providerIntentId = document.getElementById("activeIntentId").value.trim();
  if (!providerIntentId) return showToast("Enter or create a Provider Intent ID first.");
  const res = await apiFetch("/api/v1/payments/confirm", {
    method: "POST",
    body: {
      providerIntentId,
      cardBrand: document.getElementById("cardBrand").value,
      cardLast4: document.getElementById("cardLast4").value,
      scenario: document.getElementById("paymentScenario").value
    }
  });
  if (res.ok) {
    showToast(`Payment status: ${res.data.data.status}`);
    await loadOrders();
    await loadPaymentsForSelectedOrder();
  } else {
    showToast(res.data?.error?.message || "Payment confirm failed");
  }
}

async function loadPaymentsForSelectedOrder() {
  const orderId = document.getElementById("paymentOrderSelect").value;
  const list = document.getElementById("orderPaymentsList");
  if (!orderId || !state.accessToken) {
    list.innerHTML = `<p class="muted">Select an order to inspect payments.</p>`;
    return;
  }
  const res = await apiFetch(`/api/v1/payments/order/${orderId}`);
  const payments = res.data?.data || [];
  if (!payments.length) {
    list.innerHTML = `<p class="muted">No payment intents yet for this order.</p>`;
    return;
  }
  if (!document.getElementById("activeIntentId").value) {
    document.getElementById("activeIntentId").value = payments[0].providerIntentId;
  }
  const isAdmin = state.user?.role === "Admin";
  list.innerHTML = payments.map((p) => `
    <div class="list-item">
      <div>
        <strong>${esc(p.providerIntentId)}</strong>
        <div class="muted">$${Number(p.amount).toFixed(2)} • Refunded: $${Number(p.refundedAmount).toFixed(2)} • ${esc(p.cardBrand || "Card")} ${esc(p.cardLast4 || "")}</div>
        ${p.failureReason ? `<div class="muted small">${esc(p.failureReason)}</div>` : ""}
      </div>
      <div class="row-gap">
        <span class="status-badge ${esc(p.status)}">${esc(p.status)}</span>
        <button class="btn btn-secondary btn-sm" onclick="document.getElementById('activeIntentId').value='${esc(p.providerIntentId)}'">Use</button>
        ${isAdmin && (p.status === "Succeeded" || p.status === "PartiallyRefunded")
          ? `<button class="btn btn-danger btn-sm" onclick="refundPayment('${esc(p.id)}')">Refund</button>`
          : ""}
      </div>
    </div>
  `).join("");
}

async function refundPayment(paymentId) {
  const res = await apiFetch(`/api/v1/payments/${paymentId}/refund`, {
    method: "POST",
    body: { reason: "requested_by_customer" }
  });
  if (res.ok) {
    showToast("Payment refunded!");
    await loadOrders();
    await loadPaymentsForSelectedOrder();
  } else {
    showToast(res.data?.error?.message || "Refund failed");
  }
}

function generateWebhookEventId() {
  document.getElementById("webhookEventId").value = `evt_${crypto.randomUUID().slice(0, 10)}`;
}

function buildWebhookPayloadString() {
  const eventId = document.getElementById("webhookEventId").value.trim() || `evt_${crypto.randomUUID().slice(0, 10)}`;
  document.getElementById("webhookEventId").value = eventId;
  const eventType = document.getElementById("webhookEventType").value;
  const providerIntentId = document.getElementById("activeIntentId").value.trim();
  return JSON.stringify({
    eventId,
    eventType,
    providerIntentId,
    failureReason: eventType === "payment_intent.payment_failed" ? "simulated_webhook_decline" : null
  });
}

async function signWebhookDemo() {
  if (!state.accessToken) return showToast("Sign in first to call /webhook/sign-demo.");
  const providerIntentId = document.getElementById("activeIntentId").value.trim();
  if (!providerIntentId) return showToast("Set an Active Provider Intent ID first.");

  const rawBody = buildWebhookPayloadString();
  const res = await apiFetch("/api/v1/payments/webhook/sign-demo", {
    method: "POST",
    rawBody
  });
  if (res.ok && res.data?.data?.signature) {
    document.getElementById("webhookSignature").value = res.data.data.signature;
    showToast("HMAC-SHA256 signature generated!");
  } else {
    showToast(res.data?.error?.message || "Signing failed");
  }
}

async function sendWebhook() {
  const rawBody = buildWebhookPayloadString();
  const sig = document.getElementById("webhookSignature").value.trim();
  const res = await apiFetch("/api/v1/payments/webhook", {
    method: "POST",
    headers: sig ? { "X-Webhook-Signature": sig } : {},
    rawBody,
    skipAuth: true
  });
  if (res.ok) {
    showToast(res.data?.data?.message || "Webhook delivered.");
    if (state.accessToken) {
      await loadOrders();
      await loadPaymentsForSelectedOrder();
    }
  } else {
    showToast(res.data?.error?.message || "Webhook rejected");
  }
}

(async function init() {
  generateIdempotencyKey();
  generateWebhookEventId();
  renderSession();
  renderCart();
  await checkHealth();
  await loadCategories();
  await loadProducts();
  if (state.accessToken) {
    await loadOrders();
  }
})();
