import 'package:shared_preferences/shared_preferences.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:mobile/core/constants/api_constants.dart';
import 'package:mobile/core/services/api_client.dart';
import 'package:mobile/core/utils/app_logger.dart';
import 'package:mobile/features/profile/data/models/payment_intent_models.dart';
import 'package:mobile/features/profile/data/repositories/payment_repository.dart';

class StripeResult {
  final bool success;
  final String? paymentMethodId;
  final String? status;
  final String? errorMessage;

  const StripeResult({
    required this.success,
    this.paymentMethodId,
    this.status,
    this.errorMessage,
  });

  factory StripeResult.success({String? paymentMethodId, String? status}) {
    return StripeResult(
      success: true,
      paymentMethodId: paymentMethodId,
      status: status ?? 'succeeded',
    );
  }

  factory StripeResult.failure(String errorMessage) {
    return StripeResult(success: false, errorMessage: errorMessage);
  }
}

/// Stripe Test Mode integration using Stripe-hosted Checkout Sessions.
/// Raw PAN and CVC card data are never collected or transmitted by EduLab.
class StripeService {
  final String _publishableKey;

  StripeService({String? publishableKey})
    : _publishableKey = publishableKey ?? ApiConstants.stripePublishableKey;

  static const String _pendingCheckoutKey = 'edulab_pending_checkout_ref';

  bool get isTestMode => _publishableKey.startsWith('pk_test_');

  static bool isTrustedStripeCheckoutUri(Uri? uri) {
    if (uri == null || uri.scheme.toLowerCase() != 'https') return false;
    final host = uri.host.toLowerCase();
    return host == 'checkout.stripe.com' || host.endsWith('.stripe.com');
  }

  /// Opens the server-generated Stripe-hosted Checkout URL in an external browser/tab
  /// so Stripe handles card entry, 3D Secure (requires_action), and PCI scope.
  Future<StripeResult> openHostedCheckout(String checkoutUrl) async {
    try {
      final uri = Uri.tryParse(checkoutUrl);
      if (!isTrustedStripeCheckoutUri(uri)) {
        return StripeResult.failure('Untrusted or invalid Stripe Checkout URL.');
      }

      final launched = await launchUrl(
        uri!,
        mode: LaunchMode.externalApplication,
      );
      if (!launched) {
        return StripeResult.failure('Unable to open Stripe Checkout.');
      }
      return StripeResult.success(status: 'pending');
    } catch (e) {
      AppLogger.e('openHostedCheckout error', tag: 'StripeService', error: e);
      return StripeResult.failure('Unable to launch Stripe Checkout: $e');
    }
  }

  Future<void> savePendingCheckoutRef(String checkoutRef) async {
    if (checkoutRef.isEmpty) return;
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(_pendingCheckoutKey, checkoutRef);
  }

  Future<String?> loadPendingCheckoutRef() async {
    final prefs = await SharedPreferences.getInstance();
    final ref = prefs.getString(_pendingCheckoutKey);
    return (ref != null && ref.isNotEmpty) ? ref : null;
  }

  Future<void> clearPendingCheckoutRef() async {
    final prefs = await SharedPreferences.getInstance();
    await prefs.remove(_pendingCheckoutKey);
  }

  /// Polls authoritative backend payment state until completed, failed/canceled,
  /// auth error, cancellation, or timeout.
  Future<Result<PaymentResponseModel>> pollAuthoritativeStatus(
    PaymentRepository repository,
    String checkoutRef, {
    int maxAttempts = 15,
    Duration interval = const Duration(seconds: 2),
    bool Function()? isCancelled,
  }) async {
    for (int i = 0; i < maxAttempts; i++) {
      if (isCancelled?.call() == true) {
        return const Failure('Payment status polling cancelled.');
      }
      final statusRes = await repository.getCheckoutStatus(checkoutRef);
      if (isCancelled?.call() == true) {
        return const Failure('Payment status polling cancelled.');
      }
      if (statusRes is Success<PaymentResponseModel>) {
        final s = statusRes.data.status?.toLowerCase();
        if (s == 'completed' || s == 'failed' || s == 'canceled' || s == 'expired') {
          return statusRes;
        }
      } else if (statusRes is Failure<PaymentResponseModel>) {
        final lowerMsg = statusRes.message.toLowerCase();
        if (lowerMsg.contains('401') ||
            lowerMsg.contains('unauthorized') ||
            lowerMsg.contains('session') ||
            lowerMsg.contains('forbidden')) {
          return statusRes;
        }
      }
      if (i < maxAttempts - 1) {
        await Future<void>.delayed(interval);
      }
    }
    return const Failure('Payment confirmation is still pending. Please check your purchase history.');
  }
}
