using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ChurchStage.Services;
using Microsoft.Data.Sqlite;

namespace ChurchStage.Data
{
    /// <summary>
    /// Menyediakan data awal (seed) berupa 5 himne domain publik berbahasa Inggris
    /// dan sampel Alkitab King James Version (KJV) domain publik (Kejadian 1, Mazmur 23, Yohanes 3).
    /// </summary>
    public static class SeedData
    {
        /// <summary>
        /// Mengisi tabel Songs dan BibleVersions/Books/Verses apabila masing-masing masih kosong.
        /// </summary>
        public static async Task SeedIfEmptyAsync(DatabaseContext db)
        {
            ArgumentNullException.ThrowIfNull(db);

            await Task.Run(() =>
            {
                using var connection = db.GetConnection();
                using var transaction = connection.BeginTransaction();

                try
                {
                    if (GetRowCount(connection, transaction, "Songs") == 0)
                    {
                        SeedSongs(connection, transaction);
                        AppLogger.Info("SeedData: 5 himne domain publik berhasil ditambahkan.");
                    }

                    if (GetRowCount(connection, transaction, "BibleVersions") == 0)
                    {
                        SeedKjvBible(connection, transaction);
                        AppLogger.Info("SeedData: Alkitab KJV (Kejadian 1, Mazmur 23, Yohanes 3) berhasil ditambahkan.");
                    }

                    transaction.Commit();
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    AppLogger.Error("SeedData: Gagal mengisi data awal database.", ex);
                    throw;
                }
            }).ConfigureAwait(false);
        }

        /// <summary>
        /// Menambahkan 5 lagu penyembahan orisinal berbahasa Indonesia apabila belum ada di database,
        /// sehingga pengguna dengan file data.db lama tetap mendapatkan koleksi lengkap tanpa duplikasi.
        /// </summary>
        public static async Task SeedAdditionalDataIfMissingAsync(DatabaseContext db)
        {
            ArgumentNullException.ThrowIfNull(db);

            await Task.Run(() =>
            {
                using var connection = db.GetConnection();
                using var transaction = connection.BeginTransaction();

                try
                {
                    var addedSongs = SeedMissingSongs(connection, transaction, GetAdditionalIndonesianWorshipSongs());

                    transaction.Commit();

                    if (addedSongs > 0)
                    {
                        AppLogger.Info($"SeedData: {addedSongs} lagu penyembahan Indonesia tambahan berhasil ditambahkan.");
                    }
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    AppLogger.Error("SeedData: Gagal menambahkan lagu penyembahan tambahan.", ex);
                    throw;
                }
            }).ConfigureAwait(false);
        }

        private static int SeedMissingSongs(
            SqliteConnection connection,
            SqliteTransaction transaction,
            (string Title, string Author, string Lyrics)[] songs)
        {
            var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            var inserted = 0;

            using var checkCmd = connection.CreateCommand();
            checkCmd.Transaction = transaction;
            checkCmd.CommandText = "SELECT COUNT(*) FROM Songs WHERE Title = @title COLLATE NOCASE;";
            var pCheckTitle = checkCmd.Parameters.Add("@title", SqliteType.Text);
            checkCmd.Prepare();

            using var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = transaction;
            insertCmd.CommandText = @"
INSERT INTO Songs (Title, Author, Lyrics, CreatedAt, UpdatedAt)
VALUES (@title, @author, @lyrics, @createdAt, @updatedAt);";

            var pTitle = insertCmd.Parameters.Add("@title", SqliteType.Text);
            var pAuthor = insertCmd.Parameters.Add("@author", SqliteType.Text);
            var pLyrics = insertCmd.Parameters.Add("@lyrics", SqliteType.Text);
            var pCreated = insertCmd.Parameters.Add("@createdAt", SqliteType.Text);
            var pUpdated = insertCmd.Parameters.Add("@updatedAt", SqliteType.Text);
            insertCmd.Prepare();

            foreach (var song in songs)
            {
                pCheckTitle.Value = song.Title;
                var exists = Convert.ToInt64(checkCmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
                if (exists)
                {
                    continue;
                }

                pTitle.Value = song.Title;
                pAuthor.Value = song.Author;
                pLyrics.Value = song.Lyrics.Replace("\r\n", "\n");
                pCreated.Value = now;
                pUpdated.Value = now;
                insertCmd.ExecuteNonQuery();
                inserted++;
            }

            return inserted;
        }

        private static (string Title, string Author, string Lyrics)[] GetAdditionalIndonesianWorshipSongs()
        {
            return new (string Title, string Author, string Lyrics)[]
            {
                (
                    "Tuhan Adalah Terangku",
                    "ChurchStage Worship",
                    @"[Verse 1]
Saat malam terasa gelap dan sunyi
Langkahku lemah mencari arah pasti
Suara-Mu lembut memanggil hatiku
Menuntun jiwaku kembali pada-Mu

[Chorus]
Tuhan adalah terangku dan keselamatanku
Kepada siapa lagi aku harus gentar
Engkau benteng hidupku yang tak pernah goyah
Dalam naungan-Mu hatiku pun teguh

[Verse 2]
Walau badai datang menerpa jalanku
Janji-Mu bersinar menembus awan kelabu
Tangan-Mu yang kuat menopang setiap langkah
Bersama-Mu aku tak pernah sendiri

[Bridge]
Sinar kemuliaan-Mu memenuhi bumi
Kuangkat tanganku memuji nama-Mu
Hanya Engkau terang yang sejati
Selamanya kupercaya kepada-Mu"
                ),
                (
                    "Kasih-Mu Tak Berkesudahan",
                    "ChurchStage Worship",
                    @"[Verse 1]
Dari fajar menyingsing hingga senja tiba
Kurasakan hangatnya anugerah-Mu
Tak pernah Kau hitung segala kelemahanku
Namun Kau merangkulku dengan lembut

[Chorus]
Kasih-Mu tak berkesudahan ya Tuhan
Selalu baru di setiap pagi hariku
Dari generasi ke generasi Kau setia
Hidupku aman di dalam tangan-Mu

[Verse 2]
Saat dunia berubah dan tak menentu
Firman-Mu tetap berdiri selamanya
Kebaikan-Mu mengalir bagai sungai jernih
Menyegarkan jiwaku yang dahaga

[Bridge]
Kunaikkan syukur atas segala karya-Mu
Tiada yang dapat memisahkan ku dari-Mu
Kasih-Mu cukup bagiku hari ini
Dan sampai selama-lamanya"
                ),
                (
                    "Di Hadirat-Mu Aku Tenang",
                    "ChurchStage Worship",
                    @"[Verse 1]
Kutinggalkan semua beban dan resahku
Kudatang bersujud di bawah kaki-Mu
Heningkan hatiku mendengar suara-Mu
Biar Roh-Mu bekerja di dalam hidupku

[Chorus]
Di hadirat-Mu aku tenang ya Bapa
Damai-Mu melampaui segala akal
Di dekat-Mu ada kekuatan yang baru
Jiwaku dipulihkan oleh kasih-Mu

[Verse 2]
Engkau mengenal setiap isi hatiku
Bahkan sebelum kata terucap di bibirku
Dalam pelukan-Mu kutemukan pengharapan
Tiada tempat seindah hadirat-Mu

[Bridge]
Diam dan tahu Engkaulah Allahku
Yang berkuasa atas seluruh hidupku
Kuserahkan hari esokku pada-Mu
Di hadirat-Mu hatiku berserah"
                ),
                (
                    "Besar Kesetiaan-Mu Tuhan",
                    "ChurchStage Worship",
                    @"[Verse 1]
Kumenoleh melihat jalan yang kulalui
Begitu banyak mujizat yang Kau nyatakan
Di lembah kelam maupun di puncak gunung
Penyertaan-Mu tak pernah meninggalkanku

[Chorus]
Besar kesetiaan-Mu Tuhan atas hidupku
Rahmat-Mu melimpah dari hari ke hari
Segala yang kuperlukan telah Kau sediakan
Besar kesetiaan-Mu bagiku selamanya

[Verse 2]
Musim berganti namun Engkau tak berubah
Janji-Mu ya dan amin bagi umat-Mu
Biarlah seluruh hidupku menjadi pujian
Menceritakan betapa baiknya Engkau

[Bridge]
Dari dulu sekarang dan selamanya
Engkau Allah yang memegang setiap janji
Kupercaya penuh kepada rencana-Mu
Kesetiaan-Mu nyata dalam hidupku"
                ),
                (
                    "Sebab Engkau Baik",
                    "ChurchStage Worship",
                    @"[Verse 1]
Mari bersorak memuji nama Tuhan
Dengan segenap hati dan kekuatan kita
Ingatlah segala perbuatan-Nya yang ajaib
Yang membawa kita masuk dalam terang-Nya

[Chorus]
Sebab Engkau baik ya Tuhan sungguh baik
Kasih setia-Mu kekal untuk selamanya
Ku mau bersyukur dan meninggikan nama-Mu
Engkau layak menerima segala pujian

[Verse 2]
Sukacita dari-Mu menjadi kekuatanku
Menghapus air mata menggantinya dengan tawa
Di rumah-Mu kami bersatu menyembah
Merasakan lawatan kuasa Roh Kudus

[Bridge]
Haleluya segala hormat bagi-Mu
Raja di atas segala raja di bumi
Kebaikan-Mu tak pernah berhenti
Kami menyembah-Mu dengan sepenuh hati"
                ),
                (
                    "Roma 8:28 (Simfoni Worship - Worship Test)",
                    "ChurchStage Worship (Terinspirasi Roma 8:28)",
                    @"[Verse 1 | KineticZoomDrift]
Walau jalan hidup terasa berat dan tak mudah
Air mata jatuh di tengah badai yang melanda
Namun hatiku tetap memandang pada-Mu
Sebab Engkau selalu hadir di setiap musimku

[Pre-Chorus | BeatPulseFloat]
Tak ada satu pun yang terlepas dari pandangan-Mu
Semua proses hidup ini ada di tangan-Mu
Kuserahkan seluruh langkah dan harapanku
Kupercaya Engkau sedang merangkai yang terindah

[Chorus | WordEmphasisSplit]
TUHAN turut bekerja dalam segala perkara
Mendatangkan KEBAIKAN bagi yang mengasihi-Mu
RENCANA-Mu penuh KASIH dan tak pernah gagal
Hatiku PERCAYA pada janji-Mu yang kekal

[Bridge | DynamicTrackingExpand]
Di balik setiap air mata ada kemuliaan-Mu
Di balik setiap ujian ada kemenangan-Mu
Segala sesuatu indah pada waktu-Mu Tuhan
Kupercaya penuh kepada rancangan damai-Mu"
                ),
                (
                    "Roma 8:28 (Simfoni Worship - Kinetic Test)",
                    "ChurchStage Worship (Terinspirasi Roma 8:28)",
                    @"[Verse 1 | EditorialKinetic]
DI TENGAH BADAI
*KAU HADIR*

TANGAN-MU KUAT
*MENOPANGKU*

[Pre-Chorus | BeatPunch]
TAK PERNAH GAGAL
*JANJI-MU*

SEMUA PROSES
*DI TANGAN-MU*

[Chorus | EditorialKinetic]
*SEGALA SESUATU*
TURUT BEKERJA

MENDATANGKAN
*KEBAIKAN*

[Bridge | CleanWorship]
KASIH YANG
*BEGITU BESAR*

*KUPERCAYA*
RANCANGAN-MU"
                )
            };
        }

        private static long GetRowCount(SqliteConnection connection, SqliteTransaction transaction, string tableName)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = $"SELECT COUNT(*) FROM {tableName};";
            var result = cmd.ExecuteScalar();
            return result is null || result == DBNull.Value
                ? 0L
                : Convert.ToInt64(result, CultureInfo.InvariantCulture);
        }

        private static void SeedSongs(SqliteConnection connection, SqliteTransaction transaction)
        {
            var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

            var hymns = new (string Title, string Author, string Lyrics)[]
            {
                (
                    "Amazing Grace",
                    "John Newton",
                    @"[Verse 1]
Amazing grace! how sweet the sound,
That saved a wretch like me!
I once was lost, but now am found;
Was blind, but now I see.

[Verse 2]
'Twas grace that taught my heart to fear,
And grace my fears relieved;
How precious did that grace appear
The hour I first believed!

[Verse 3]
Through many dangers, toils, and snares,
I have already come;
'Tis grace hath brought me safe thus far,
And grace will lead me home.

[Verse 4]
The Lord has promised good to me,
His Word my hope secures;
He will my shield and portion be,
As long as life endures.

[Verse 5]
When we've been there ten thousand years,
Bright shining as the sun,
We've no less days to sing God's praise
Than when we'd first begun."
                ),
                (
                    "Holy, Holy, Holy",
                    "Reginald Heber",
                    @"[Verse 1]
Holy, holy, holy! Lord God Almighty!
Early in the morning our song shall rise to Thee;
Holy, holy, holy, merciful and mighty!
God in three Persons, blessed Trinity!

[Verse 2]
Holy, holy, holy! All the saints adore Thee,
Casting down their golden crowns around the glassy sea;
Cherubim and seraphim falling down before Thee,
Which wert, and art, and evermore shalt be.

[Verse 3]
Holy, holy, holy! Though the darkness hide Thee,
Though the eye of sinful man Thy glory may not see;
Only Thou art holy; there is none beside Thee,
Perfect in power, in love, and purity.

[Verse 4]
Holy, holy, holy! Lord God Almighty!
All Thy works shall praise Thy Name, in earth, and sky, and sea;
Holy, holy, holy! merciful and mighty!
God in three Persons, blessed Trinity!"
                ),
                (
                    "It Is Well With My Soul",
                    "Horatio Spafford",
                    @"[Verse 1]
When peace, like a river, attendeth my way,
When sorrows like sea billows roll;
Whatever my lot, Thou hast taught me to say,
It is well, it is well with my soul.

[Chorus]
It is well with my soul,
It is well, it is well with my soul.

[Verse 2]
Though Satan should buffet, though trials should come,
Let this blest assurance control,
That Christ hath regarded my helpless estate,
And hath shed His own blood for my soul.

[Verse 3]
My sin, oh, the bliss of this glorious thought!
My sin, not in part but the whole,
Is nailed to the cross, and I bear it no more,
Praise the Lord, praise the Lord, O my soul!

[Verse 4]
And Lord, haste the day when the faith shall be sight,
The clouds be rolled back as a scroll;
The trump shall resound, and the Lord shall descend,
Even so, it is well with my soul."
                ),
                (
                    "Rock of Ages",
                    "Augustus Toplady",
                    @"[Verse 1]
Rock of Ages, cleft for me,
Let me hide myself in Thee;
Let the water and the blood,
From Thy wounded side which flowed,
Be of sin the double cure,
Save from wrath and make me pure.

[Verse 2]
Not the labors of my hands
Can fulfill Thy law's demands;
Could my zeal no respite know,
Could my tears forever flow,
All for sin could not atone;
Thou must save, and Thou alone.

[Verse 3]
Nothing in my hand I bring,
Simply to the cross I cling;
Naked, come to Thee for dress;
Helpless, look to Thee for grace;
Foul, I to the fountain fly;
Wash me, Savior, or I die.

[Verse 4]
While I draw this fleeting breath,
When my eyes shall close in death,
When I rise to worlds unknown,
And behold Thee on Thy throne,
Rock of Ages, cleft for me,
Let me hide myself in Thee."
                ),
                (
                    "Blessed Assurance",
                    "Fanny Crosby",
                    @"[Verse 1]
Blessed assurance, Jesus is mine!
Oh, what a foretaste of glory divine!
Heir of salvation, purchase of God,
Born of His Spirit, washed in His blood.

[Chorus]
This is my story, this is my song,
Praising my Savior all the day long;
This is my story, this is my song,
Praising my Savior all the day long.

[Verse 2]
Perfect submission, perfect delight,
Visions of rapture now burst on my sight;
Angels descending, bring from above
Echoes of mercy, whispers of love.

[Verse 3]
Perfect submission, all is at rest,
I in my Savior am happy and blest,
Watching and waiting, looking above,
Filled with His goodness, lost in His love."
                )
            };

            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = @"
INSERT INTO Songs (Title, Author, Lyrics, CreatedAt, UpdatedAt)
VALUES (@title, @author, @lyrics, @createdAt, @updatedAt);";

            var pTitle = cmd.Parameters.Add("@title", SqliteType.Text);
            var pAuthor = cmd.Parameters.Add("@author", SqliteType.Text);
            var pLyrics = cmd.Parameters.Add("@lyrics", SqliteType.Text);
            var pCreated = cmd.Parameters.Add("@createdAt", SqliteType.Text);
            var pUpdated = cmd.Parameters.Add("@updatedAt", SqliteType.Text);
            cmd.Prepare();

            foreach (var hymn in hymns)
            {
                pTitle.Value = hymn.Title;
                pAuthor.Value = hymn.Author;
                pLyrics.Value = hymn.Lyrics.Replace("\r\n", "\n");
                pCreated.Value = now;
                pUpdated.Value = now;
                cmd.ExecuteNonQuery();
            }
        }

        private static void SeedKjvBible(SqliteConnection connection, SqliteTransaction transaction)
        {
            // Masukkan versi King James Version (domain publik).
            int versionId;
            using (var versionCmd = connection.CreateCommand())
            {
                versionCmd.Transaction = transaction;
                versionCmd.CommandText = @"
INSERT INTO BibleVersions (Code, Name, Language)
VALUES ('KJV', 'King James Version', 'en');
SELECT last_insert_rowid();";
                versionId = Convert.ToInt32(versionCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            // Masukkan daftar kitab awal: Genesis (1), Psalms (19), John (43).
            var books = new (int BookNumber, string Name, string Abbreviation)[]
            {
                (1, "Genesis", "Gen"),
                (19, "Psalms", "Ps"),
                (43, "John", "John")
            };

            using (var bookCmd = connection.CreateCommand())
            {
                bookCmd.Transaction = transaction;
                bookCmd.CommandText = @"
INSERT INTO BibleBooks (VersionId, BookNumber, Name, Abbreviation)
VALUES (@versionId, @bookNumber, @name, @abbreviation);";

                var pVersion = bookCmd.Parameters.Add("@versionId", SqliteType.Integer);
                var pBookNum = bookCmd.Parameters.Add("@bookNumber", SqliteType.Integer);
                var pName = bookCmd.Parameters.Add("@name", SqliteType.Text);
                var pAbbr = bookCmd.Parameters.Add("@abbreviation", SqliteType.Text);
                bookCmd.Prepare();

                foreach (var book in books)
                {
                    pVersion.Value = versionId;
                    pBookNum.Value = book.BookNumber;
                    pName.Value = book.Name;
                    pAbbr.Value = book.Abbreviation;
                    bookCmd.ExecuteNonQuery();
                }
            }

            // Masukkan seluruh ayat Genesis 1 (1-31), Psalm 23 (1-6), dan John 3 (1-36).
            var verses = new List<(int BookNumber, int Chapter, int Verse, string Text)>
            {
                // Genesis 1:1-31 (KJV)
                (1, 1, 1, "In the beginning God created the heaven and the earth."),
                (1, 1, 2, "And the earth was without form, and void; and darkness was upon the face of the deep. And the Spirit of God moved upon the face of the waters."),
                (1, 1, 3, "And God said, Let there be light: and there was light."),
                (1, 1, 4, "And God saw the light, that it was good: and God divided the light from the darkness."),
                (1, 1, 5, "And God called the light Day, and the darkness he called Night. And the evening and the morning were the first day."),
                (1, 1, 6, "And God said, Let there be a firmament in the midst of the waters, and let it divide the waters from the waters."),
                (1, 1, 7, "And God made the firmament, and divided the waters which were under the firmament from the waters which were above the firmament: and it was so."),
                (1, 1, 8, "And God called the firmament Heaven. And the evening and the morning were the second day."),
                (1, 1, 9, "And God said, Let the waters under the heaven be gathered together unto one place, and let the dry land appear: and it was so."),
                (1, 1, 10, "And God called the dry land Earth; and the gathering together of the waters called he Seas: and God saw that it was good."),
                (1, 1, 11, "And God said, Let the earth bring forth grass, the herb yielding seed, and the fruit tree yielding fruit after his kind, whose seed is in itself, upon the earth: and it was so."),
                (1, 1, 12, "And the earth brought forth grass, and herb yielding seed after his kind, and the tree yielding fruit, whose seed was in itself, after his kind: and God saw that it was good."),
                (1, 1, 13, "And the evening and the morning were the third day."),
                (1, 1, 14, "And God said, Let there be lights in the firmament of the heaven to divide the day from the night; and let them be for signs, and for seasons, and for days, and years:"),
                (1, 1, 15, "And let them be for lights in the firmament of the heaven to give light upon the earth: and it was so."),
                (1, 1, 16, "And God made two great lights; the greater light to rule the day, and the lesser light to rule the night: he made the stars also."),
                (1, 1, 17, "And God set them in the firmament of the heaven to give light upon the earth,"),
                (1, 1, 18, "And to rule over the day and over the night, and to divide the light from the darkness: and God saw that it was good."),
                (1, 1, 19, "And the evening and the morning were the fourth day."),
                (1, 1, 20, "And God said, Let the waters bring forth abundantly the moving creature that hath life, and fowl that may fly above the earth in the open firmament of heaven."),
                (1, 1, 21, "And God created great whales, and every living creature that moveth, which the waters brought forth abundantly, after their kind, and every winged fowl after his kind: and God saw that it was good."),
                (1, 1, 22, "And God blessed them, saying, Be fruitful, and multiply, and fill the waters in the seas, and let fowl multiply in the earth."),
                (1, 1, 23, "And the evening and the morning were the fifth day."),
                (1, 1, 24, "And God said, Let the earth bring forth the living creature after his kind, cattle, and creeping thing, and beast of the earth after his kind: and it was so."),
                (1, 1, 25, "And God made the beast of the earth after his kind, and cattle after their kind, and every thing that creepeth upon the earth after his kind: and God saw that it was good."),
                (1, 1, 26, "And God said, Let us make man in our image, after our likeness: and let them have dominion over the fish of the sea, and over the fowl of the air, and over the cattle, and over all the earth, and over every creeping thing that creepeth upon the earth."),
                (1, 1, 27, "So God created man in his own image, in the image of God created he him; male and female created he them."),
                (1, 1, 28, "And God blessed them, and God said unto them, Be fruitful, and multiply, and replenish the earth, and subdue it: and have dominion over the fish of the sea, and over the fowl of the air, and over every living thing that moveth upon the earth."),
                (1, 1, 29, "And God said, Behold, I have given you every herb bearing seed, which is upon the face of all the earth, and every tree, in the which is the fruit of a tree yielding seed; to you it shall be for meat."),
                (1, 1, 30, "And to every beast of the earth, and to every fowl of the air, and to every thing that creepeth upon the earth, wherein there is life, I have given every green herb for meat: and it was so."),
                (1, 1, 31, "And God saw every thing that he had made, and, behold, it was very good. And the evening and the morning were the sixth day."),

                // Psalm 23:1-6 (KJV)
                (19, 23, 1, "The LORD is my shepherd; I shall not want."),
                (19, 23, 2, "He maketh me to lie down in green pastures: he leadeth me beside the still waters."),
                (19, 23, 3, "He restoreth my soul: he leadeth me in the paths of righteousness for his name's sake."),
                (19, 23, 4, "Yea, though I walk through the valley of the shadow of death, I will fear no evil: for thou art with me; thy rod and thy staff they comfort me."),
                (19, 23, 5, "Thou preparest a table before me in the presence of mine enemies: thou anointest my head with oil; my cup runneth over."),
                (19, 23, 6, "Surely goodness and mercy shall follow me all the days of my life: and I will dwell in the house of the LORD for ever."),

                // John 3:1-36 (KJV)
                (43, 3, 1, "There was a man of the Pharisees, named Nicodemus, a ruler of the Jews:"),
                (43, 3, 2, "The same came to Jesus by night, and said unto him, Rabbi, we know that thou art a teacher come from God: for no man can do these miracles that thou doest, except God be with him."),
                (43, 3, 3, "Jesus answered and said unto him, Verily, verily, I say unto thee, Except a man be born again, he cannot see the kingdom of God."),
                (43, 3, 4, "Nicodemus saith unto him, How can a man be born when he is old? can he enter the second time into his mother's womb, and be born?"),
                (43, 3, 5, "Jesus answered, Verily, verily, I say unto thee, Except a man be born of water and of the Spirit, he cannot enter into the kingdom of God."),
                (43, 3, 6, "That which is born of the flesh is flesh; and that which is born of the Spirit is spirit."),
                (43, 3, 7, "Marvel not that I said unto thee, Ye must be born again."),
                (43, 3, 8, "The wind bloweth where it listeth, and thou hearest the sound thereof, but canst not tell whence it cometh, and whither it goeth: so is every one that is born of the Spirit."),
                (43, 3, 9, "Nicodemus answered and said unto him, How can these things be?"),
                (43, 3, 10, "Jesus answered and said unto him, Art thou a master of Israel, and knowest not these things?"),
                (43, 3, 11, "Verily, verily, I say unto thee, We speak that we do know, and testify that we have seen; and ye receive not our witness."),
                (43, 3, 12, "If I have told you earthly things, and ye believe not, how shall ye believe, if I tell you of heavenly things?"),
                (43, 3, 13, "And no man hath ascended up to heaven, but he that came down from heaven, even the Son of man which is in heaven."),
                (43, 3, 14, "And as Moses lifted up the serpent in the wilderness, even so must the Son of man be lifted up:"),
                (43, 3, 15, "That whosoever believeth in him should not perish, but have eternal life."),
                (43, 3, 16, "For God so loved the world, that he gave his only begotten Son, that whosoever believeth in him should not perish, but have everlasting life."),
                (43, 3, 17, "For God sent not his Son into the world to condemn the world; but that the world through him might be saved."),
                (43, 3, 18, "He that believeth on him is not condemned: but he that believeth not is condemned already, because he hath not believed in the name of the only begotten Son of God."),
                (43, 3, 19, "And this is the condemnation, that light is come into the world, and men loved darkness rather than light, because their deeds were evil."),
                (43, 3, 20, "For every one that doeth evil hateth the light, neither cometh to the light, lest his deeds should be reproved."),
                (43, 3, 21, "But he that doeth truth cometh to the light, that his deeds may be made manifest, that they are wrought in God."),
                (43, 3, 22, "After these things came Jesus and his disciples into the land of Judaea; and there he tarried with them, and baptized."),
                (43, 3, 23, "And John also was baptizing in Aenon near to Salim, because there was much water there: and they came, and were baptized."),
                (43, 3, 24, "For John was not yet cast into prison."),
                (43, 3, 25, "Then there arose a question between some of John's disciples and the Jews about purifying."),
                (43, 3, 26, "And they came unto John, and said unto him, Rabbi, he that was with thee beyond Jordan, to whom thou barest witness, behold, the same baptizeth, and all men come to him."),
                (43, 3, 27, "John answered and said, A man can receive nothing, except it be given him from heaven."),
                (43, 3, 28, "Ye yourselves bear me witness, that I said, I am not the Christ, but that I am sent before him."),
                (43, 3, 29, "He that hath the bride is the bridegroom: but the friend of the bridegroom, which standeth and heareth him, rejoiceth greatly because of the bridegroom's voice: this my joy therefore is fulfilled."),
                (43, 3, 30, "He must increase, but I must decrease."),
                (43, 3, 31, "He that cometh from above is above all: he that is of the earth is earthly, and speaketh of the earth: he that cometh from heaven is above all."),
                (43, 3, 32, "And what he hath seen and heard, that he testifieth; and no man receiveth his testimony."),
                (43, 3, 33, "He that hath received his testimony hath set to his seal that God is true."),
                (43, 3, 34, "For he whom God hath sent speaketh the words of God: for God giveth not the Spirit by measure unto him."),
                (43, 3, 35, "The Father loveth the Son, and hath given all things into his hand."),
                (43, 3, 36, "He that believeth on the Son hath everlasting life: and he that believeth not the Son shall not see life; but the wrath of God abideth on him.")
            };

            using var verseCmd = connection.CreateCommand();
            verseCmd.Transaction = transaction;
            verseCmd.CommandText = @"
INSERT INTO BibleVerses (VersionId, BookNumber, Chapter, Verse, Text)
VALUES (@versionId, @bookNumber, @chapter, @verse, @text);";

            var pVer = verseCmd.Parameters.Add("@versionId", SqliteType.Integer);
            var pBook = verseCmd.Parameters.Add("@bookNumber", SqliteType.Integer);
            var pChap = verseCmd.Parameters.Add("@chapter", SqliteType.Integer);
            var pVerse = verseCmd.Parameters.Add("@verse", SqliteType.Integer);
            var pText = verseCmd.Parameters.Add("@text", SqliteType.Text);
            verseCmd.Prepare();

            foreach (var v in verses)
            {
                pVer.Value = versionId;
                pBook.Value = v.BookNumber;
                pChap.Value = v.Chapter;
                pVerse.Value = v.Verse;
                pText.Value = v.Text;
                verseCmd.ExecuteNonQuery();
            }
        }
    }
}
