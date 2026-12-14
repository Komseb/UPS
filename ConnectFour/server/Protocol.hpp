#ifndef PROTOCOL_HPP
#define PROTOCOL_HPP

#include <string>
#include <map>

class Message {
public:
    std::string command;
    int message_id;
    std::map<std::string, std::string> parameters;

    Message();
    explicit Message(const std::string& cmd, int msg_id = -1);

    // Nastavení parametrů
    void set(const std::string& key, const std::string& value);
    void set(const std::string& key, int value);

    std::string get(const std::string& key, const std::string& default_val = "") const;
    int getInt(const std::string& key, int default_val = 0) const;
    bool tryGetInt(const std::string& key, int& out_val) const;
    bool has(const std::string& key) const;

    std::string serialize() const;

    static bool parse(const std::string& raw, Message& out_msg, std::string& error_reason);
};

#endif // PROTOCOL_HPP
