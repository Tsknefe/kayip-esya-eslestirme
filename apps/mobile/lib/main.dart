import 'package:material_ui/material_ui.dart';

import 'api/auth_api.dart';
import 'home_page.dart';

const paper = Color(0xFFF7F5ED);
const ink = Color(0xFF192923);
const green = Color(0xFF174B3E);
const mint = Color(0xFFE0EEE5);
const muted = Color(0xFF4A5D54);
const accent = Color(0xFFAD3624);
const rule = Color(0xFFC1C9BD);
const cardBg = Color(0xFFFFFDF8);
const cardBorder = Color(0xFFD7DFD5);
const focusGreen = Color(0xFF277154);
const tabBg = Color(0xFFEAF1FA);

void main() => runApp(const KayipEsyaApp());

class KayipEsyaApp extends StatelessWidget {
  const KayipEsyaApp({super.key});

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      debugShowCheckedModeBanner: false,
      title: 'Kayıp Eşya',
      theme: ThemeData(
        scaffoldBackgroundColor: paper,
        colorScheme: ColorScheme.fromSeed(seedColor: green)
            .copyWith(primary: green, surface: cardBg),
        inputDecorationTheme: InputDecorationTheme(
          filled: true,
          fillColor: cardBg,
          contentPadding: const EdgeInsets.all(12),
          enabledBorder: OutlineInputBorder(
            borderRadius: BorderRadius.circular(4),
            borderSide: const BorderSide(color: Color(0xFF9DAF9F)),
          ),
          focusedBorder: OutlineInputBorder(
            borderRadius: BorderRadius.circular(4),
            borderSide: const BorderSide(color: focusGreen, width: 2),
          ),
        ),
      ),
      home: const LoginPage(),
    );
  }
}

class LoginPage extends StatefulWidget {
  const LoginPage({super.key});

  @override
  State<LoginPage> createState() => _LoginPageState();
}

class _LoginPageState extends State<LoginPage> {
  final identifierController = TextEditingController();
  final passwordController = TextEditingController();

  bool busy = false;

  @override
  void dispose() {
    identifierController.dispose();
    passwordController.dispose();
    super.dispose();
  }

  void clearCredentials() {
    identifierController.clear();
    passwordController.clear();
  }

  Future<void> submitLogin() async {
    if (busy) return;

    if (register || mode > 1) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Bu işlem henüz etkin değil.')),
      );
      return;
    }

    final identifier = identifierController.text.trim();
    final password = passwordController.text;

    if (identifier.isEmpty ||
        password.isEmpty ||
        (mode == 1 && !RegExp(r'^[0-9]{1,32}$').hasMatch(identifier))) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Giriş bilgilerinizi kontrol edin.')),
      );
      return;
    }

    FocusScope.of(context).unfocus();
    setState(() => busy = true);

    try {
      final session = await AuthApi().login(
        student: mode == 1,
        identifier: identifier,
        password: password,
      );

      if (!mounted) return;

      clearCredentials();

      Navigator.of(context).pushReplacement(
        MaterialPageRoute<void>(
          builder: (context) => HomePage(
            session: session,
            onLogout: () {
              Navigator.of(context).pushAndRemoveUntil(
                MaterialPageRoute<void>(builder: (_) => const LoginPage()),
                (_) => false,
              );
            },
          ),
        ),
      );
    } on AuthException catch (error) {
      if (!mounted) return;
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text(error.message)));
    } catch (_) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Sunucu bağlantısı kurulamadı.')),
      );
    } finally {
      if (mounted) {
        passwordController.clear();
        setState(() => busy = false);
      }
    }
  }

  int mode = 0;
  bool register = false;

  static const names = [
    'Normal kullanıcı',
    'Öğrenci',
    'Teslim noktası görevlisi',
    'Yönetici',
  ];

  static const descriptions = [
    'E-posta ile giriş',
    'Öğrenci numarası ile giriş',
    'Teslim ve iletişim işlemleri',
    'Yönetim paneli',
  ];

  static const icons = [
    Icons.person_outline,
    Icons.school_outlined,
    Icons.badge_outlined,
    Icons.admin_panel_settings_outlined,
  ];

  String get heading {
    if (mode == 1) {
      return register ? 'Öğrenci başvurusu' : 'Öğrenci girişi';
    }
    if (mode == 2) return 'Teslim noktası görevlisi girişi';
    if (mode == 3) return 'Yönetici girişi';
    return register ? 'Normal kullanıcı kaydı' : 'Normal kullanıcı girişi';
  }

  Widget accountCard(int index) {
    final selected = mode == index;

    return Semantics(
      button: true,
      selected: selected,
      child: Material(
        color: selected ? mint : cardBg,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(10),
          side: BorderSide(
            color: selected ? focusGreen : cardBorder,
            width: selected ? 2 : 1,
          ),
        ),
        child: InkWell(
          key: ValueKey('mode-$index'),
          borderRadius: BorderRadius.circular(10),
          onTap: busy
              ? null
              : () => setState(() {
                  clearCredentials();
                  mode = index;
                  register = false;
                }),
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Icon(icons[index], color: green, size: 23),
                    const Spacer(),
                    if (selected)
                      const Icon(
                        Icons.radio_button_checked,
                        color: green,
                        size: 16,
                      ),
                  ],
                ),
                const SizedBox(height: 7),
                Text(
                  names[index],
                  style: const TextStyle(
                    color: green,
                    fontSize: 14,
                    height: 1.35,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  descriptions[index],
                  style: const TextStyle(
                    color: muted,
                    fontSize: 12,
                    height: 1.4,
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  Widget accountRow(int first, int second) {
    return IntrinsicHeight(
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Expanded(child: accountCard(first)),
          const SizedBox(width: 8),
          Expanded(child: accountCard(second)),
        ],
      ),
    );
  }

  Widget field(
    String label, {
    bool password = false,
    bool numeric = false,
    bool email = false,
  }) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 18),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            label,
            style: const TextStyle(
              color: green,
              fontWeight: FontWeight.w600,
              fontSize: 14,
            ),
          ),
          const SizedBox(height: 7),
          Semantics(
            label: label,
            child: TextField(
              enabled: !busy,
              controller: register
                  ? null
                  : password
                  ? passwordController
                  : identifierController,
              obscureText: password,
              autocorrect: false,
              enableSuggestions: !password,
              keyboardType: numeric
                  ? TextInputType.number
                  : email
                  ? TextInputType.emailAddress
                  : TextInputType.text,
              decoration: const InputDecoration(),
            ),
          ),
        ],
      ),
    );
  }

  Widget tab(String title, bool registration) {
    final selected = register == registration;

    return Expanded(
      child: OutlinedButton(
        style: OutlinedButton.styleFrom(
          backgroundColor: selected ? mint : tabBg,
          foregroundColor: selected ? green : muted,
          minimumSize: const Size.fromHeight(48),
          side: BorderSide.none,
          shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
        ),
        onPressed: busy
            ? null
            : () => setState(() {
                clearCredentials();
                register = registration;
              }),
        child: Text(title, style: const TextStyle(fontWeight: FontWeight.w600)),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: SafeArea(
        child: SingleChildScrollView(
          child: Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 610),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 20),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    const SizedBox(height: 16),
                    const Row(
                      children: [
                        CircleAvatar(
                          radius: 22,
                          backgroundColor: green,
                          child: Text(
                            'KE',
                            style: TextStyle(
                              color: Colors.white,
                              fontWeight: FontWeight.bold,
                            ),
                          ),
                        ),
                        SizedBox(width: 12),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                'Kayıp Eşya',
                                style: TextStyle(
                                  fontSize: 16,
                                  color: ink,
                                  fontWeight: FontWeight.bold,
                                ),
                              ),
                              Text(
                                'Kampüs eşya eşleştirme portalı',
                                style: TextStyle(color: muted, fontSize: 12),
                              ),
                            ],
                          ),
                        ),
                        SizedBox(width: 8),
                        Text(
                          'Giriş yapılmadı',
                          style: TextStyle(color: muted, fontSize: 12),
                        ),
                      ],
                    ),
                    const SizedBox(height: 10),
                    const Divider(color: rule),
                    const SizedBox(height: 38),
                    const Text(
                      'KAMPÜS KAYIP EŞYA PORTALI',
                      style: TextStyle(
                        color: green,
                        fontSize: 12,
                        letterSpacing: 1.3,
                        fontWeight: FontWeight.bold,
                      ),
                    ),
                    const SizedBox(height: 16),
                    const Text.rich(
                      TextSpan(
                        children: [
                          TextSpan(text: 'Kampüste\nizini '),
                          TextSpan(
                            text: 'bul.',
                            style: TextStyle(
                              color: accent,
                              fontStyle: FontStyle.italic,
                            ),
                          ),
                        ],
                      ),
                      style: TextStyle(
                        fontFamily: 'serif',
                        fontSize: 43,
                        height: 1.02,
                        letterSpacing: -1.5,
                        color: ink,
                      ),
                    ),
                    const SizedBox(height: 18),
                    const Text(
                      'Kayıp ve bulunan eşyaların yolları burada kesişir.',
                      style: TextStyle(color: muted, fontSize: 15, height: 1.6),
                    ),
                    const SizedBox(height: 16),
                    const Divider(color: cardBorder),
                    const SizedBox(height: 13),
                    Text(
                      heading,
                      style: const TextStyle(
                        color: ink,
                        fontSize: 21,
                        fontWeight: FontWeight.bold,
                      ),
                    ),
                    const SizedBox(height: 20),
                    const Text(
                      'Hesap türünü seç',
                      style: TextStyle(
                        color: muted,
                        fontSize: 13,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                    const SizedBox(height: 12),
                    LayoutBuilder(
                      builder: (context, constraints) {
                        if (constraints.maxWidth < 300) {
                          return Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              for (var i = 0; i < 4; i++) ...[
                                accountCard(i),
                                if (i != 3) const SizedBox(height: 8),
                              ],
                            ],
                          );
                        }

                        return Column(
                          children: [
                            accountRow(0, 1),
                            const SizedBox(height: 8),
                            accountRow(2, 3),
                          ],
                        );
                      },
                    ),
                    const SizedBox(height: 24),
                    if (mode < 2)
                      Container(
                        padding: const EdgeInsets.all(3),
                        decoration: BoxDecoration(
                          color: tabBg,
                          borderRadius: BorderRadius.circular(8),
                        ),
                        child: Row(
                          children: [
                            tab('Giriş yap', false),
                            tab('Kayıt ol', true),
                          ],
                        ),
                      ),
                    const SizedBox(height: 18),
                    Column(
                      key: ValueKey('$mode-$register'),
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        if (register && mode < 2) ...[
                          if (mode == 1)
                            field('Öğrenci numarası', numeric: true),
                          field('Ad soyad'),
                          field('E-posta', email: true),
                          field('Şifre (en az 8 karakter)', password: true),
                        ] else ...[
                          field(
                            mode == 1 ? 'Öğrenci numarası' : 'E-posta',
                            numeric: mode == 1,
                            email: mode != 1,
                          ),
                          field('Şifre', password: true),
                        ],
                        FilledButton(
                          key: const ValueKey('submit'),
                          style: FilledButton.styleFrom(
                            backgroundColor: green,
                            foregroundColor: Colors.white,
                            minimumSize: const Size.fromHeight(44),
                            shape: RoundedRectangleBorder(
                              borderRadius: BorderRadius.circular(4),
                            ),
                          ),
                          onPressed: busy ? null : submitLogin,
                          child: Text(
                            register ? 'Hesap oluştur' : 'Giriş yap',
                            style: const TextStyle(fontWeight: FontWeight.bold),
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 22),
                    const Text(
                      'Kişisel veri işleme bilgilendirmesi ve kayıt belgeleri API entegrasyonu sırasında eklenecektir.',
                      style: TextStyle(color: muted, fontSize: 13, height: 1.6),
                    ),
                    const SizedBox(height: 20),
                    const Text(
                      'Geliştirme önizlemesi. Gerçek hesap bilgilerinizi girmeyin.',
                      style: TextStyle(color: muted, fontSize: 13, height: 1.6),
                    ),
                    const SizedBox(height: 30),
                    Image.asset(
                      'assets/branding/campus_illustration.png',
                      fit: BoxFit.contain,
                      semanticLabel: 'Çizgisel kampüs illüstrasyonu',
                    ),
                    const SizedBox(height: 34),
                    const Divider(color: rule),
                    const SizedBox(height: 18),
                    const Text(
                      'Kaybolan eşyaların eşleştirme puanı sahiplik kanıtı değildir.\nHassas kişisel bilgileri ilanlarda paylaşmayın.',
                      textAlign: TextAlign.center,
                      style: TextStyle(color: muted, fontSize: 12, height: 1.6),
                    ),
                    const SizedBox(height: 24),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
