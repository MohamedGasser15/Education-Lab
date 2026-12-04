import 'package:flutter_test/flutter_test.dart';
import 'package:mobile/core/constants/api_constants.dart';
import 'package:mobile/core/services/api_client.dart';
import 'package:mobile/core/services/stripe_service.dart';
import 'package:mobile/features/profile/data/models/payment_intent_models.dart';
import 'package:mobile/features/profile/data/repositories/payment_repository.dart';
import 'package:shared_preferences/shared_preferences.dart';

class _FakePaymentRepository extends PaymentRepository {
  final List<Result<PaymentResponseModel>> responses;
  int calls = 0;

  _FakePaymentRepository(this.responses);

  @override
  Future<Result<PaymentResponseModel>> getCheckoutStatus(
    String referenceOrStripeId,
  ) async {
    final idx = calls < responses.length ? calls : responses.length - 1;
    calls++;
    return responses[idx];
  }
}

void main() {
  group('StripeService & Payment Contract Tests', () {
    test('default Stripe key is Test Mode pk_test_', () {
      final service = StripeService();
      expect(service.isTestMode, isTrue);
    });

    test('openHostedCheckout rejects invalid or non-http URLs', () async {
      final service = StripeService();
      final res = await service.openHostedCheckout('javascript:alert(1)');
      expect(res.success, isFalse);
      expect(res.errorMessage, isNotNull);
    });

    test('PaymentResponseModel parses checkout session and status fields', () {
      final model = PaymentResponseModel.fromJson({
        'success': true,
        'paymentIntentId': 'pi_test_123',
        'sessionId': 'cs_test_123',
        'checkoutUrl': 'https://checkout.stripe.com/c/pay/cs_test_123',
        'checkoutReferenceId': 'chk_abc',
        'status': 'pending',
        'amount': 49.99,
        'currency': 'usd',
      });

      expect(model.success, isTrue);
      expect(model.paymentIntentId, 'pi_test_123');
      expect(model.sessionId, 'cs_test_123');
      expect(model.checkoutUrl, 'https://checkout.stripe.com/c/pay/cs_test_123');
      expect(model.checkoutReferenceId, 'chk_abc');
      expect(model.status, 'pending');
      expect(model.amount, 49.99);
      expect(model.currency, 'usd');
    });

    test('ApiConstants.checkoutStatusPath formats authoritative status endpoint', () {
      expect(
        ApiConstants.checkoutStatusPath('chk_123'),
        'Payment/checkout-status/chk_123',
      );
    });

    test('openHostedCheckout rejects non-HTTPS and untrusted external hosts', () async {
      final service = StripeService();
      expect(
        (await service.openHostedCheckout('http://checkout.stripe.com/pay/cs_1')).success,
        isFalse,
      );
      expect(
        (await service.openHostedCheckout('https://evil.example.com/pay/cs_1')).success,
        isFalse,
      );
      expect(
        StripeService.isTrustedStripeCheckoutUri(
          Uri.parse('https://checkout.stripe.com/c/pay/cs_test_123'),
        ),
        isTrue,
      );
    });

    test('pollAuthoritativeStatus stops immediately on cancellation or 401 unauthorized', () async {
      final service = StripeService();
      final repo401 = _FakePaymentRepository([
        const Failure('401 Unauthorized'),
        const Success(PaymentResponseModel(success: true, status: 'completed')),
      ]);

      final res401 = await service.pollAuthoritativeStatus(
        repo401,
        'chk_1',
        maxAttempts: 5,
        interval: Duration.zero,
      );
      expect(res401, isA<Failure<PaymentResponseModel>>());
      expect(repo401.calls, 1);

      final repoCancel = _FakePaymentRepository([
        const Success(PaymentResponseModel(success: false, status: 'pending')),
      ]);
      final resCancel = await service.pollAuthoritativeStatus(
        repoCancel,
        'chk_2',
        maxAttempts: 5,
        interval: Duration.zero,
        isCancelled: () => true,
      );
      expect(resCancel, isA<Failure<PaymentResponseModel>>());
      expect(repoCancel.calls, 0);
    });

    test('pending checkout reference persists and clears across app restarts', () async {
      SharedPreferences.setMockInitialValues({});
      final service = StripeService();

      expect(await service.loadPendingCheckoutRef(), isNull);
      await service.savePendingCheckoutRef('chk_persist_1');
      expect(await service.loadPendingCheckoutRef(), 'chk_persist_1');
      await service.clearPendingCheckoutRef();
      expect(await service.loadPendingCheckoutRef(), isNull);
    });
  });
}
