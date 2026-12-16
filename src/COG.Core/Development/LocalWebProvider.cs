namespace Cog;

// Passive catalog for a local development stack. Discovering server, mail,
// certificate or administration software must never start it or connect to it.
sealed class LocalWebProvider:ProviderBase
{
    public override IEnumerable<InstrumentDefinition> Definitions()
    {
        const string web="Web servers",db="Databases",tools="Web development",xampp="www.apachefriends.org/";
        foreach(var (id,name,category,vendor,files,docs) in new[]
        {
            ("mysql-server","MySQL server",db,"Oracle","mysqld.exe","dev.mysql.com/doc/"),
            ("mariadb-server","MariaDB server",db,"MariaDB","mariadbd.exe","mariadb.com/docs/"),
            ("db-admin","Database administration",db,"SQL client","mysqladmin.exe|mariadb-admin.exe",xampp),
            ("db-backup","Database backup",db,"SQL client","mariadb-dump.exe|mariadb-backup.exe|mysqldump.exe|mariabackup.exe",xampp),
            ("db-maintenance","Database maintenance",db,"SQL client","mariadb-check.exe|mariadb-upgrade.exe|mysqlcheck.exe|mysql_upgrade.exe",xampp),
            ("php-admin","PHP database console",db,"Local web application","",xampp),
            ("jdbc","JDBC driver",db,"JDBC","mariadb-java-client-*.jar|postgresql-*.jar|sqlite-jdbc-*.jar|mssql-jdbc-*.jar",xampp),
            ("python-db","Python database adapter",db,"Python package","pyodbc*.pyd","pypi.org/"),
            ("php-extension","PHP extension",tools,"PHP module","php_*.dll","www.php.net/manual/en/extensions.php"),
            ("php-cgi","PHP CGI",tools,"PHP","php-cgi.exe","www.php.net/"),
            ("pear","PEAR",tools,"PEAR","pear.bat","pear.php.net/"),
            ("composer","Composer",tools,"Composer","composer.bat|composer.exe|composer.phar","getcomposer.org/doc/"),
            ("openssl","OpenSSL",tools,"OpenSSL","openssl.exe","docs.openssl.org/"),
            ("perl","Perl",tools,"Perl","perl.exe","www.perl.org/"),
            ("tomcat-native","Tomcat native library",web,"Apache","tcnative-*.dll","tomcat.apache.org/native-doc/"),
            ("ftp-server","FileZilla Server",web,"FileZilla","filezillaserver.exe","filezilla-project.org/"),
            ("mercury","Mercury Mail",web,"Mercury","mercury.exe",xampp),
            ("webalizer","Webalizer",web,"Webalizer","webalizer.exe",xampp),
            ("mail-relay","Local mail utility",web,"Mail transport","sendmail.exe|mailtodisk.exe",xampp),
            ("mailpit","Mailpit",web,"Mailpit","mailpit.exe","mailpit.axllent.org/"),
            ("redis","Redis server",db,"Redis","redis-server.exe","redis.io/docs/"),
            ("redis-cli","Redis client",db,"Redis","redis-cli.exe","redis.io/docs/"),
            ("mkcert","Local certificate manager",tools,"mkcert","mkcert.exe","github.com/FiloSottile/mkcert"),
            ("xampp-dashboard","XAMPP dashboard",web,"Apache Friends","",xampp)
        })yield return Define(id,name,category,vendor,files,docs,activation:ActivationKind.Metadata);
    }

    internal static string Alias(string id)=>id switch
    {
        "panel"=>"xampp","php86"=>"php","mariadb"=>"mariadb-server","mariadb-client"=>"mariadb",
        "mysqladmin"=>"db-admin","dump" or "backup"=>"db-backup","check" or "upgrade"=>"db-maintenance",
        "phpmyadmin" or "adminer"=>"php-admin","filezilla"=>"ftp-server","sendmail" or "mailtodisk"=>"mail-relay",
        "dashboard"=>"xampp-dashboard","phpredis" or "xdebug" or "sqlsrv" or "sqlsrv86" or "pdo_sqlsrv" or "pdo_sqlsrv86"=>"php-extension",
        "mariadb-jdbc" or "postgresql-jdbc" or "sqlite-jdbc" or "sqlserver-jdbc"=>"jdbc",
        "pymysql" or "psycopg" or "pyodbc"=>"python-db",
        "php" or "php-cgi" or "pear" or "composer" or "apache" or "tomcat" or "tomcat-native" or "perl" or "webalizer" or
        "openssl" or "mercury" or "redis" or "redis-cli" or "mailpit" or "mkcert"=>id,
        _=>""
    };

    internal static bool MariaDb(string path)
    {
        string? folder=Path.GetDirectoryName(path);
        if(folder==null)return false;
        // MariaDB also supplies tools with legacy MySQL names.
        return DevelopmentSources.SafeFile(Path.Combine(folder,"mariadb.exe")) &&
            (DevelopmentSources.SafeFile(Path.Combine(folder,"mariadb-admin.exe")) ||
             DevelopmentSources.SafeFile(Path.Combine(folder,"mariadbd.exe")));
    }
}
