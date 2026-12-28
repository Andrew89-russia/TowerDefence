Tower Defence 2.0.0 | Optional Fika 3.0.0 | SPT 5.0.0

КООПЕРАТИВ • ЭКСПЕРИМЕНТАЛЬНАЯ СБОРКА

Для одиночной игры пропусти эту папку. Адаптер не заменяет Fika.
Сначала проверьте обычный рейд Fika без Tower Defence на тестовых профилях.
На сервере нужен Fika Server 3.0.0. Каждый игрок устанавливает Fika Client
3.0.0, основной Tower Defence 2.0.0 и затем копирует BepInEx из Optional-Fika
в корень своей SPT. Обе DLL должны оказаться рядом в
BepInEx\plugins\TowerDefence. На сервере отдельный мод Tower Defence не нужен.

Каждый игрок открывает Tower Defence и выбирает одинаковую зону и сложность.
Хост создаёт лобби Fika. Гости присоединяются. До F10 проверьте, что все
появились внутри зоны и видят панель волны. Волнами и закупками управляет
хост. Очки за убийства игроков идут в общую казну. После победы сначала
гости выходят по F11, затем хост, когда гости отключатся.

Для первого теста используйте одного хоста и одного гостя. Не используйте
headless, наблюдателя, переходы между картами или переподключение.
Синхронизация ящика, аирдропа, союзников и результатов выхода требует
проверки в живом рейде. При проблеме сохраните LogOutput.log обеих сторон.
Для отключения адаптера вынесите TowerDefence.Fika.dll из plugins у всех.

CO-OP • EXPERIMENTAL BUILD

Skip this folder for solo play. Install Fika separately and verify a normal
Fika raid with test profiles first. Use Fika Server 3.0.0 on the server.
Each player needs Fika Client 3.0.0 and base Tower Defence 2.0.0. Then merge
Optional-Fika/BepInEx into each SPT root. Both Tower Defence DLLs belong in
BepInEx\plugins\TowerDefence. No separate Tower Defence server mod is needed.

All players must open Tower Defence and select the same zone and difficulty.
The host creates a Fika lobby and guests join. Before F10, check that everyone
spawned in the zone and sees the wave HUD. The host starts waves and buys
supplies. Player kills contribute to the shared balance. After victory guests
extract first with F11. The host can extract once all guests disconnect.

Test with one host and one guest first. Headless, spectator, transit and
reconnect sessions are unsupported. Supply crate, airdrop, defender sync and
extraction results still need live verification. Save both LogOutput.log files
when reporting issues. To disable, remove TowerDefence.Fika.dll on all clients.
